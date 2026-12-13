using System;
using System.Device.Gpio;
using System.Device.Spi;
using System.Device.Adc;
using System.Device.Pwm;
using System.Device.I2c;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using NilFramework.Scheduling;
using NilFramework.Hardware;

#if QUALIFY_ADS1115 || QUALIFY_ADSIRQ
using Iot.Device.Ads1115;
#endif

namespace G491Qualification;

public static class Program
{
    // STM32 logical numbering is port * 16 + bit, not header position.
    private const int Led = Pins.PA5;       // Onboard LD2.
    private const int Button = Pins.PC13;   // Onboard B1.
    private sealed class Cell { public int Value; }
    private static int edges;
    private static int serialEvents;

    [DllImport("nilframework", EntryPoint = "g491_trace", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Trace(int stage, int first, int second);
    [DllImport("nilframework", EntryPoint = "g491_raise_exti", CallingConvention = CallingConvention.Cdecl)]
    private static extern void RaiseExti();
    [DllImport("nilframework", EntryPoint = "g491_handles", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Handles();
    [DllImport("nilframework", EntryPoint = "g491_message", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Message(byte[] text, int length);
    [DllImport("nilframework", EntryPoint = "g491_soak_snapshot", CallingConvention = CallingConvention.Cdecl)]
    private static extern int SoakSnapshot(int round, int elapsedMilliseconds, int continuations, int emit);
    [DllImport("nilframework", EntryPoint = "g491_i2c_activity", CallingConvention = CallingConvention.Cdecl)]
    private static extern int I2cActivity();

    private static void Require(bool condition, int code)
    {
        if (!condition) { Trace(90, code, 0); throw new InvalidOperationException("Hardware qualification failed."); }
    }

    private static void Changed(object sender, PinValueChangedEventArgs args)
    {
        Require(args.PinNumber == Button, 10);
        edges++;
        Trace(21, edges, (int)args.ChangeType);
    }

    private static void SerialReceived(object sender, SerialDataReceivedEventArgs args) { serialEvents++; }

    private static void IrqDebounce()
    {
        // Real NVIC/EXTI entry with software triggers; no electrical edge is claimed.
        using var controller = new GpioController();
        using var button = controller.OpenPin(Button, PinMode.Input);
        button.DebounceTimeout = TimeSpan.FromMilliseconds(50);
        button.ValueChanged += Changed;
        RaiseExti();
        Thread.Sleep(5);
        RaiseExti();
        Thread.Sleep(100);
        Scheduler.RunOnce();
        Require(edges == 1, 20); // Capture time, rather than delayed delivery time.
        RaiseExti();
        Thread.Sleep(1);
        Scheduler.RunOnce();
        Require(edges == 2, 21);
        button.ValueChanged -= Changed;
        RaiseExti();
        Thread.Sleep(1);
        Scheduler.RunOnce();
        Require(edges == 2, 22);
        button.DebounceTimeout = TimeSpan.Zero;
        button.ValueChanged += Changed;
        for (int i = 0; i < 8; i++) { RaiseExti(); Thread.Sleep(1); }
        GC.Collect();
        Scheduler.RunOnce();
        Trace(24, edges, Scheduler.DroppedGpioEvents);
        Require(edges == 10 && Scheduler.DroppedGpioEvents == 0, 23);
        button.ValueChanged -= Changed;
        Trace(23, edges, Scheduler.DroppedGpioEvents);
    }

    private static void CheckBytes(byte[] sent, byte[] received, int code)
    {
        for (int i = 0; i < sent.Length; i++) Require(sent[i] == received[i], code);
    }

    private static void UartLoopback()
    {
        // USART1 PA9 TX -> PA10 RX; ST-LINK VCOM remains on USART2.
        for (int round = 0; round < 64; round++)
        {
            using (var serial = new SerialPort("COM1", 115200))
            {
                serial.ReadTimeout = 500;
                serial.WriteTimeout = 500;
                serial.Open();
                serial.DataReceived += SerialReceived;
                var sent = new byte[64];
                var received = new byte[64];
                for (int i = 0; i < sent.Length; i++) sent[i] = (byte)(i * 37 + round);
                serial.Write(sent, 0, sent.Length);
                GC.Collect();
                Scheduler.RunOnce();
                int count = 0;
                while (count < received.Length) count += serial.Read(received, count, received.Length - count);
                CheckBytes(sent, received, 30);
                serial.ReadTimeout = 5;
                bool timeout = false;
                try { serial.Read(received, 0, 1); } catch (TimeoutException) { timeout = true; }
                Require(timeout, 31);
                serial.DataReceived -= SerialReceived;
            }
            GC.Collect();
            if ((round + 1) % 16 == 0) Trace(30, round + 1, serialEvents);
        }
        Require(serialEvents > 0, 32);
    }

    private static void SpiLoopback()
    {
        // SPI1 PB5 MOSI -> PB4 MISO; PB3 SCK and PA4 CS remain unconnected.
        for (int round = 0; round < 32; round++)
        {
            Trace(41, round, 0);
            using (var spi = SpiDevice.Create(new SpiConnectionSettings(1, 4) { ClockFrequency = 1000000 }))
            {
                Trace(41, round, 1);
                var sent = new byte[128];
                var received = new byte[128];
                for (int i = 0; i < sent.Length; i++) sent[i] = (byte)(i * 29 + round);
                spi.TransferFullDuplex(new SpanByte(sent), new SpanByte(received));
                Trace(41, round, 2);
                CheckBytes(sent, received, 40);
                Array.Clear(received, 0, received.Length);
                using (var operation = spi.BeginTransferFullDuplex(new SpanByte(sent), new SpanByte(received)))
                {
                    long began = Scheduler.NowTicks;
                    while (!operation.Poll() && Scheduler.NowTicks - began < 20000000) GC.Collect();
                    Trace(42, (int)operation.State, operation.NativeResult);
                    Trace(43, operation.Transferred, sent.Length);
                    Require(operation.State == NilFramework.Devices.DeviceOperationState.Completed && operation.NativeResult == 0 && operation.Transferred == sent.Length, 44);
                }
                CheckBytes(sent, received, 45);
                Array.Clear(received, 0, received.Length);
                var transfer = spi.TransferFullDuplexAsync(new SpanByte(sent), new SpanByte(received), 1000);
                Trace(41, round, 3);
                long start = Scheduler.NowTicks;
                while (!transfer.IsCompleted && Scheduler.NowTicks - start < 20000000)
                {
                    Scheduler.RunOnce();
                    GC.Collect();
                }
                Require(transfer.IsCompleted, 41);
                transfer.GetAwaiter().GetResult();
                CheckBytes(sent, received, 42);
            }
            GC.Collect();
            if ((round + 1) % 8 == 0) Trace(40, round + 1, Scheduler.PendingContinuations);
        }
        Require(Scheduler.PendingContinuations == 0, 43);
    }

    private static void AnalogLoopback()
    {
        // PA8 TIM1_CH1 -> PA0 ADC1_IN1. Verify 0%/100% levels, not waveform accuracy.
        var controller = new AdcController();
        Require(controller.ResolutionInBits == 12, 50);
        for (int round = 0; round < 32; round++)
        {
            using (var adc = controller.OpenChannel(0))
            using (var pwm = PwmChannel.CreateFromPin(8, 1000, 0))
            {
                pwm.Start();
                Thread.Sleep(5);
                int low = adc.ReadValue();
                pwm.DutyCycle = 1;
                Thread.Sleep(5);
                int high = adc.ReadValue();
                Require(low < controller.MaxValue / 10 && high > controller.MaxValue * 9 / 10, 51);
                GC.Collect();
                pwm.Stop();
                if ((round + 1) % 8 == 0) Trace(50, low, high);
            }
            GC.Collect();
        }
    }

    private static void Wait(Task task)
    {
        long start = Scheduler.NowTicks;
        while (!task.IsCompleted && Scheduler.NowTicks - start < 20000000)
        {
            Scheduler.RunOnce();
            GC.Collect();
        }
        Require(task.IsCompleted, 60);
    }

    private static void I2cPeer()
    {
        // PB9 SDA/PB8 SCL to the dedicated 0x48 register-memory test peer.
        for (int round = 0; round < 32; round++)
        {
            using (var device = I2cDevice.Create(new I2cConnectionSettings(1, 0x48)))
            {
                var identity = new byte[4];
                var read = device.WriteRead(new SpanByte(new byte[] { 0 }), new SpanByte(identity));
                Require(read.Status == I2cTransferStatus.FullTransfer && read.BytesTransferred == 5, 70);
                Require(identity[0] == 78 && identity[1] == 73 && identity[2] == 76 && identity[3] == 49, 71);
                var write = new byte[17];write[0] = 0x20;
                for (int i = 1; i < write.Length; i++) write[i] = (byte)(round * 13 + i);
                var stored = device.Write(new SpanByte(write));
                Require(stored.Status == I2cTransferStatus.FullTransfer && stored.BytesTransferred == 17, 72);
                var bytes = new byte[16];
                var transfer = device.WriteReadAsync(new SpanByte(new byte[] { 0x20 }), new SpanByte(bytes), 1000);
                Wait(transfer);
                var result = transfer.GetAwaiter().GetResult();
                Require(result.Status == I2cTransferStatus.FullTransfer && result.BytesTransferred == 17, 73);
                for (int i = 0; i < bytes.Length; i++) Require(bytes[i] == write[i + 1], 74);
            }
            using (var missing = I2cDevice.Create(new I2cConnectionSettings(1, 0x49)))
            {
                var nack = missing.Write(new SpanByte(new byte[] { 0 }));
                Require(nack.Status == I2cTransferStatus.SlaveAddressNotAcknowledged && nack.BytesTransferred == 0, 75);
            }
            GC.Collect();
            Require(Handles() == 0 && Scheduler.PendingContinuations == 0, 76);
            if ((round + 1) % 8 == 0) Trace(70, round + 1, Handles());
        }
    }

    private static int SignedBigEndian(byte[] bytes, int offset)
    {
        int value = bytes[offset] * 256 + bytes[offset + 1];
        return value >= 32768 ? value - 65536 : value;
    }

#if QUALIFY_ADSIRQ
    private sealed class AdsReadySink
    {
        public int Count;
        public void Ready() { Count++; }
    }

    private static void AwaitAdsEvents(AdsReadySink sink, int target)
    {
        long began = Scheduler.NowTicks;
        while (sink.Count < target && Scheduler.NowTicks - began < 20000000)
        {
            Scheduler.RunOnce(16);Thread.Sleep(1);
        }
        Trace(180, sink.Count, target);
        Require(sink.Count >= target, 180);
    }

    private static void AdsIrqQualification()
    {
        // ALERT is open-drain; the unmodified driver configures InputPullUp.
        // Encoding 0 is 8 SPS on ADS1115 and 128 SPS on ADS1015-like modules.
        const int alert = Pins.PA4; // CN7-32. A0 need not be grounded for IRQ checks.
        using var gpio = new GpioController();
        for (int round = 0; round < 5; round++)
        {
            var sink = new AdsReadySink();
            using (var chip = new Ads1115(I2cDevice.Create(new I2cConnectionSettings(1, 0x48)),
                gpio, alert, false, InputMultiplexer.AIN0, MeasuringRange.FS4096,
                DataRate.SPS008, DeviceMode.PowerDown))
            {
                chip.AlertReadyAsserted += sink.Ready;
                chip.EnableConversionReady();
                AwaitAdsEvents(sink, 8);
                GC.Collect();int count = sink.Count;
                AwaitAdsEvents(sink, count + 2);
                short raw = chip.ReadRaw();Trace(181, round, raw);
                chip.AlertReadyAsserted -= sink.Ready;
                count = sink.Count;
                long began = Scheduler.NowTicks;
                while (Scheduler.NowTicks - began < 2000000) { Scheduler.RunOnce(16);Thread.Sleep(1); }
                Require(sink.Count == count, 182);
                chip.AlertReadyAsserted += sink.Ready;
                AwaitAdsEvents(sink, count + 4);
                chip.AlertReadyAsserted -= sink.Ready;
            }
            int disposedCount = sink.Count;
            Thread.Sleep(30);Scheduler.RunOnce(32);GC.Collect();
            Require(sink.Count == disposedCount && !gpio.IsPinOpen(alert), 183);
            Require(Handles() == 0 && Scheduler.PendingContinuations == 0 && Scheduler.DroppedGpioEvents == 0, 184);
            Trace(182, round, sink.Count);
            Require(SoakSnapshot(round, 0, Scheduler.PendingContinuations, 1) == 0, 185);
            // Successful pin reuse proves the driver's ownership was released.
            using (var pin = gpio.OpenPin(alert, PinMode.InputPullUp)) Require(pin.Read() == PinValue.High, 186);
        }
    }
#endif

#if QUALIFY_ADS1115
    [DllImport("nilframework", EntryPoint = "g491_ads_conversion_ms", CallingConvention = CallingConvention.Cdecl)]
    private static extern int AdsConversionMilliseconds();
    [DllImport("nilframework", EntryPoint = "g491_ads_raw_reference", CallingConvention = CallingConvention.Cdecl)]
    private static extern int AdsRawReference();

    private static int AdsRegister(I2cDevice sensor, byte register)
    {
        var bytes = new byte[2];
        var pending = sensor.WriteReadAsync(new SpanByte(new byte[] { register }), new SpanByte(bytes), 1000);
        Wait(pending);var result = pending.GetAwaiter().GetResult();
        Require(result.Status == I2cTransferStatus.FullTransfer && result.BytesTransferred == 3, 160);
        return (bytes[0] << 8) | bytes[1];
    }

    private static void Ads1115Qualification()
    {
        // ADDR and A0 are grounded; ALERT is deliberately not connected.
        int zeroFailures = 0;int family = 0;
        using (var sensor = I2cDevice.Create(new I2cConnectionSettings(1, 0x48)))
        {
            Trace(160, 0x48, AdsRegister(sensor, 1));
            for (int round = 0; round < 8; round++)
            {
                // Native timing excludes stress-GC overhead from rate detection.
                int milliseconds = AdsConversionMilliseconds();
                int config = AdsRegister(sensor, 1);
                int raw = AdsRegister(sensor, 0);if (raw >= 32768) raw -= 65536;
                Trace(161, round + 1, milliseconds);Trace(162, raw, config);
                Require((config & 0x7fff) == 0x4303, 163);
                int detected = milliseconds >= 3 && milliseconds <= 25 ? 1015 :
                    milliseconds >= 70 && milliseconds <= 180 ? 1115 : 0;
                Trace(164, detected, milliseconds);
                Require(detected != 0 && (family == 0 || family == detected), 164);
                family = detected;
                if (raw < -80 || raw > 80) zeroFailures++;
                Require(family != 1015 || (raw & 15) == 0, 165);
                GC.Collect();
            }
        }
        for (int round = 0; round < 8; round++)
        {
            using (var chip = new Ads1115(I2cDevice.Create(new I2cConnectionSettings(1, 0x48)),
                InputMultiplexer.AIN0, MeasuringRange.FS4096, DataRate.SPS128, DeviceMode.PowerDown))
            {
                for (int sample = 0; sample < 4; sample++)
                {
                    short raw = chip.ReadRaw();
                    double volts = chip.RawToVoltage(raw).Volts;
                    Trace(163, round * 4 + sample + 1, raw);
                    int reference = AdsRawReference();Trace(166, raw, reference);
                    Require(reference == raw, 172);
                    if (raw < -80 || raw > 80 || volts < -0.01 || volts > 0.01) zeroFailures++;
                    Require(volts == raw * 0.000125, 166);
                    Require(family != 1015 || (raw & 15) == 0, 170);
                    var live = new Cell { Value = sample };GC.Collect();Require(live.Value == sample, 167);
                }
            }
            GC.Collect();Require(Handles() == 0 && Scheduler.PendingContinuations == 0, 168);
            Require(SoakSnapshot(round, 0, Scheduler.PendingContinuations, 1) == 0, 169);
        }
        Trace(165, family, zeroFailures);
        Require(zeroFailures == 0, 171);
    }
#endif

    private static void Gy273()
    {
        int address = 0x1e;
        int register = 0x0a;
        byte[] identity = new byte[3];
        using (var hmc = I2cDevice.Create(new I2cConnectionSettings(1, address)))
        {
            var probe = hmc.WriteRead(new SpanByte(new byte[] { 0x0a }), new SpanByte(identity));
            Trace(80, address, (int)probe.Status);
            if (probe.Status == I2cTransferStatus.FullTransfer)
            {
                Require(probe.BytesTransferred == 4, 80);
                Trace(81, identity[0], identity[1] * 256 + identity[2]);
                Require(identity[0] == 0x48 && identity[1] == 0x34 && identity[2] == 0x33, 81);
            }
            else
            {
                Require(probe.Status == I2cTransferStatus.SlaveAddressNotAcknowledged, 82);
                address = 0x0d;register = 0x0d;identity = new byte[1];
            }
        }
        using (var sensor = I2cDevice.Create(new I2cConnectionSettings(1, address)))
        {
            // First identify and check repeated-start DMA without configuring unknown silicon.
            for (int round = 0; round < 32; round++)
            {
                var received = new byte[identity.Length];
                var read = sensor.WriteReadAsync(new SpanByte(new byte[] { (byte)register }), new SpanByte(received), 1000);
                Wait(read);
                var result = read.GetAwaiter().GetResult();
                Trace(82, address, (int)result.Status);
                Require(result.Status == I2cTransferStatus.FullTransfer && result.BytesTransferred == (uint)(received.Length + 1), 83);
                if (address == 0x1e) CheckBytes(identity, received, 84);
                else
                {
                    Trace(83, address, received[0]);
                    Require(received[0] == 0xff, 85); // QMC-compatible candidate, not unique chip identity.
                }
                GC.Collect();
                Require(Handles() == 0 && Scheduler.PendingContinuations == 0, 86);
            }
            if (address == 0x1e)
            {
                var setup = sensor.Write(new SpanByte(new byte[] { 0, 0x70, 0x20, 0 }));
                Require(setup.Status == I2cTransferStatus.FullTransfer && setup.BytesTransferred == 4, 87);
                try
                {
                    for (int sample = 0; sample < 12; sample++)
                    {
                        long began = Scheduler.NowTicks;
                        var status = new byte[1];
                        while (true)
                        {
                            var polled = sensor.WriteRead(new SpanByte(new byte[] { 9 }), new SpanByte(status));
                            Require(polled.Status == I2cTransferStatus.FullTransfer && polled.BytesTransferred == 2, 88);
                            if ((status[0] & 1) != 0) break;
                            Require(Scheduler.NowTicks - began < 10000000, 89);
                            Thread.Sleep(5);
                        }
                        var raw = new byte[6];
                        var data = sensor.WriteReadAsync(new SpanByte(new byte[] { 3 }), new SpanByte(raw), 1000);
                        Wait(data);
                        var result = data.GetAwaiter().GetResult();
                        Require(result.Status == I2cTransferStatus.FullTransfer && result.BytesTransferred == 7, 90);
                        Trace(84, SignedBigEndian(raw, 0), SignedBigEndian(raw, 4)); // X, Y.
                        Trace(85, sample + 1, SignedBigEndian(raw, 2)); // Z follows X in the wire layout.
                        GC.Collect();
                    }
                }
                finally
                {
                    var stopped = sensor.Write(new SpanByte(new byte[] { 2, 3 }));
                    Require(stopped.Status == I2cTransferStatus.FullTransfer && stopped.BytesTransferred == 2, 91);
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SoakCycle(int round)
    {
        using var sensor = I2cDevice.Create(new I2cConnectionSettings(1, 0x1e));
        var identity = new byte[3];
        var probe = sensor.WriteRead(new SpanByte(new byte[] { 10 }), new SpanByte(identity));
        Require(probe.Status == I2cTransferStatus.FullTransfer && probe.BytesTransferred == 4, 100);
        Require(identity[0] == 0x48 && identity[1] == 0x34 && identity[2] == 0x33, 101);
        var setup = sensor.Write(new SpanByte(new byte[] { 0, 0x70, 0x20, 0 }));
        Require(setup.Status == I2cTransferStatus.FullTransfer && setup.BytesTransferred == 4, 102);
        try
        {
            var status = new byte[1];
            long start = Scheduler.NowTicks;
            while (true)
            {
                var state = sensor.WriteRead(new SpanByte(new byte[] { 9 }), new SpanByte(status));
                Require(state.Status == I2cTransferStatus.FullTransfer && state.BytesTransferred == 2, 103);
                if ((status[0] & 1) != 0) break;
                Require(Scheduler.NowTicks - start < 10000000, 104);
                Scheduler.RunOnce();Thread.Sleep(2);
            }
            var bytes = new byte[6];
            var read = sensor.WriteReadAsync(new SpanByte(new byte[] { 3 }), new SpanByte(bytes), 1000);
            Wait(read);
            var result = read.GetAwaiter().GetResult();
            Require(result.Status == I2cTransferStatus.FullTransfer && result.BytesTransferred == 7, 105);
            var cell = new Cell { Value = round };
            GC.Collect();Require(cell.Value == round, 106);
        }
        finally
        {
            var stopped = sensor.Write(new SpanByte(new byte[] { 2, 3 }));
            Require(stopped.Status == I2cTransferStatus.FullTransfer && stopped.BytesTransferred == 2, 107);
        }
    }

    private const int CoexistenceSeconds = 1800;
    private static void CoexistenceCycle(int round)
    {
        // Requires USART1 and SPI1 loopbacks plus an H43 GY-273 at 0x1e.
        using var gpio = new GpioController();
        using var led = gpio.OpenPin(Led, PinMode.Output);
        using var input = gpio.OpenPin(Button, PinMode.Input);
        input.DebounceTimeout = TimeSpan.Zero;
        input.ValueChanged += Changed;
        using var spi = SpiDevice.Create(new SpiConnectionSettings(1, Pins.PA4) { ClockFrequency = 1000000 });
        using var i2c = I2cDevice.Create(new I2cConnectionSettings(1, 0x1e));
        using var serial = new SerialPort("COM1", 115200);
        using var adc = new AdcController().OpenChannel(0);
        using var pwm = PwmChannel.CreateFromPin(Pins.PA8, 1000, 0.5);
        serial.ReadTimeout = 1000;serial.WriteTimeout = 1000;serial.Open();pwm.Start();
        var sent = new byte[32];var received = new byte[32];var uart = new byte[32];var identity = new byte[3];
        for (int i = 0; i < sent.Length; i++) sent[i] = (byte)(i * 29 + round);
        var first = spi.TransferFullDuplexAsync(new SpanByte(sent), new SpanByte(received), 1000);
        var second = i2c.WriteReadAsync(new SpanByte(new byte[] { 0x0a }), new SpanByte(identity), 1000);
        serial.Write(sent, 0, sent.Length);
        int count = 0;
        while (count < uart.Length) { int n = serial.Read(uart, count, uart.Length - count);Require(n > 0, 191);count += n; }
        int before = edges;RaiseExti();GC.Collect();Wait(first);Wait(second);Scheduler.RunOnce();
        first.GetAwaiter().GetResult();var result = second.GetAwaiter().GetResult();
        Require(result.Status == I2cTransferStatus.FullTransfer && result.BytesTransferred == 4, 192);
        Require(identity[0] == 0x48 && identity[1] == 0x34 && identity[2] == 0x33, 193);
        CheckBytes(sent, received, 194);CheckBytes(sent, uart, 195);
        double ratio = adc.ReadRatio();Require(ratio >= 0 && ratio <= 1, 196);
        pwm.DutyCycle = ratio;led.Write((round & 1) == 0 ? PinValue.High : PinValue.Low);
        Require(edges == before + 1 && Scheduler.DroppedGpioEvents == 0, 197);
        input.ValueChanged -= Changed;pwm.Stop();
    }

    private static void CoexistenceSoak()
    {
        for (int warmup = 0; warmup < 16; warmup++) CoexistenceCycle(warmup);
        GC.Collect();Require(SoakSnapshot(0, 0, Scheduler.PendingContinuations, 1) == 0, 198);
        long start = Scheduler.NowTicks;int round = 0, nextReport = 10000;
        while (Scheduler.NowTicks - start < (long)CoexistenceSeconds * 10000000)
        {
            CoexistenceCycle(round++);GC.Collect();
            Require(Handles() == 0 && Scheduler.PendingContinuations == 0, 199);
            int elapsed = (int)((Scheduler.NowTicks - start) / 10000);
            int emit = elapsed >= nextReport ? 1 : 0;
            Require(SoakSnapshot(round, elapsed, Scheduler.PendingContinuations, emit) == 0, 200);
            if (emit != 0) nextReport += 10000;
        }
        Require(SoakSnapshot(round, (int)((Scheduler.NowTicks - start) / 10000), Scheduler.PendingContinuations, 1) == 0, 201);
    }

    private static void Gy273Soak()
    {
        for (int warmup = 0; warmup < 16; warmup++) SoakCycle(warmup);
        GC.Collect();
        Require(SoakSnapshot(0, 0, Scheduler.PendingContinuations, 1) == 0, 108);
        long start = Scheduler.NowTicks;
        int round = 0, nextReport = 10000;
        while (Scheduler.NowTicks - start < 9000000000L)
        {
            SoakCycle(round++);
            GC.Collect();
            Require(Handles() == 0 && Scheduler.PendingContinuations == 0, 109);
            int milliseconds = (int)((Scheduler.NowTicks - start) / 10000);
            int emit = milliseconds >= nextReport ? 1 : 0;
            Require(SoakSnapshot(round, milliseconds, Scheduler.PendingContinuations, emit) == 0, 110);
            if (emit != 0) nextReport += 10000;
        }
        GC.Collect();
        Require(SoakSnapshot(round, (int)((Scheduler.NowTicks - start) / 10000), Scheduler.PendingContinuations, 1) == 0, 111);
    }

    private static void HmcIdentity(I2cDevice sensor, int code)
    {
        var bytes = new byte[3];
        var result = sensor.WriteRead(new SpanByte(new byte[] { 10 }), new SpanByte(bytes));
        Trace(121, code, (int)result.Status);
        Require(result.Status == I2cTransferStatus.FullTransfer && result.BytesTransferred == 4, code);
        Require(bytes[0] == 0x48 && bytes[1] == 0x34 && bytes[2] == 0x33, code + 1);
    }

    private static void ReleasedBuffers(byte[] bytes, int code)
    {
        Require((I2cActivity() & 3) == 0 && Handles() == 0 && Scheduler.PendingContinuations == 0, code);
        for (int i = 0; i < bytes.Length; i++) bytes[i] = 0xa5;
        GC.Collect();Thread.Sleep(60);Scheduler.RunOnce();
        for (int i = 0; i < bytes.Length; i++) Require(bytes[i] == 0xa5, code + 1);
    }

    private static int AwaitRxDma(Task pending, int code)
    {
        long began = Scheduler.NowTicks;
        int flags = I2cActivity();
        while ((flags & 10) != 10 && !pending.IsCompleted && Scheduler.NowTicks - began < 1000000)
        {
            Scheduler.RunOnce(1);flags = I2cActivity();
        }
        if ((flags & 10) != 10 || pending.IsCompleted) Trace(124, code, flags + (pending.IsCompleted ? 256 : 0));
        Require((flags & 10) == 10 && !pending.IsCompleted, code);
        return flags;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void I2cFaultCycle(int round)
    {
        using (var missing = I2cDevice.Create(new I2cConnectionSettings(1, 0x1f)))
        {
            var bytes = new byte[3];
            var nack = missing.WriteRead(new SpanByte(new byte[] { 10 }), new SpanByte(bytes));
            Require(nack.Status == I2cTransferStatus.SlaveAddressNotAcknowledged && nack.BytesTransferred == 0, 120);
            var pending = missing.WriteReadAsync(new SpanByte(new byte[] { 10 }), new SpanByte(bytes), 1000);
            Wait(pending);
            var failed = pending.GetAwaiter().GetResult();
            Require(failed.Status == I2cTransferStatus.SlaveAddressNotAcknowledged && failed.BytesTransferred == 0, 121);
            Trace(120, round, 4);
        }
        using (var sensor = I2cDevice.Create(new I2cConnectionSettings(1, 0x1e)))
        {
            HmcIdentity(sensor, 122);
            var bytes = new byte[512];
            using (var cancellation = new CancellationTokenSource())
            {
                var pending = sensor.WriteReadAsync(new SpanByte(new byte[] { 10 }), new SpanByte(bytes), 1000, cancellation.Token);
                int active = AwaitRxDma(pending, 124);
                cancellation.Cancel();Wait(pending);
                bool caught = false;
                try { pending.GetAwaiter().GetResult(); } catch (OperationCanceledException) { caught = true; }
                Require(caught, 125);
                Trace(122, round, active);
            }
            ReleasedBuffers(bytes, 126);
            HmcIdentity(sensor, 128);
            // A 512-byte RX takes over 46 ms at 100 kHz. Leave startup/GC room
            // while keeping the deadline inside the physical transfer window.
            var expired = sensor.WriteReadAsync(new SpanByte(new byte[] { 10 }), new SpanByte(bytes), 40);
            int running = AwaitRxDma(expired, 130);
            Thread.Sleep(15);Wait(expired);
            bool timeout = false;
            try { expired.GetAwaiter().GetResult(); } catch (TimeoutException) { timeout = true; }
            Require(timeout, 131);
            Trace(123, round, running);
            ReleasedBuffers(bytes, 132);
            HmcIdentity(sensor, 134);
            var good = new byte[3];
            var restarted = sensor.WriteReadAsync(new SpanByte(new byte[] { 10 }), new SpanByte(good), 1000);
            Wait(restarted);
            var success = restarted.GetAwaiter().GetResult();
            Require(success.Status == I2cTransferStatus.FullTransfer && success.BytesTransferred == 4, 136);
            Require(good[0] == 0x48 && good[1] == 0x34 && good[2] == 0x33, 137);
        }
        Require((I2cActivity() & 3) == 0 && Handles() == 0 && Scheduler.PendingContinuations == 0, 138);
    }

    private static void I2cFaults()
    {
        for (int warmup = 0; warmup < 4; warmup++) I2cFaultCycle(-warmup - 1);
        GC.Collect();Require(SoakSnapshot(0, 0, Scheduler.PendingContinuations, 1) == 0, 139);
        for (int round = 1; round <= 32; round++)
        {
            I2cFaultCycle(round);GC.Collect();
            Require(SoakSnapshot(round, 0, Scheduler.PendingContinuations, 1) == 0, 140);
        }
    }

    private static void SpiRecovery()
    {
        for (int round = 0; round < 16; round++)
        {
            using (var spi = SpiDevice.Create(new SpiConnectionSettings(1, 4) { ClockFrequency = 62500 }))
            {
                var sent = new byte[512];
                var received = new byte[512];
                for (int i = 0; i < sent.Length; i++) sent[i] = (byte)(i * 19 + round);
                using (var cancellation = new CancellationTokenSource())
                {
                    var cancelled = spi.TransferFullDuplexAsync(new SpanByte(sent), new SpanByte(received), 1000, cancellation.Token);
                    cancellation.Cancel();
                    Wait(cancelled);
                    bool caught = false;
                    try { cancelled.GetAwaiter().GetResult(); } catch (OperationCanceledException) { caught = true; }
                    Require(caught && Handles() == 0, 61);
                }
                var expired = spi.TransferFullDuplexAsync(new SpanByte(sent), new SpanByte(received), 1);
                Wait(expired);
                bool timeout = false;
                try { expired.GetAwaiter().GetResult(); } catch (TimeoutException) { timeout = true; }
                Require(timeout && Handles() == 0, 62);
                Array.Clear(received, 0, received.Length);
                var restarted = spi.TransferFullDuplexAsync(new SpanByte(sent), new SpanByte(received), 1000);
                Wait(restarted);
                restarted.GetAwaiter().GetResult();
                CheckBytes(sent, received, 63);
                Require(Handles() == 0 && Scheduler.PendingContinuations == 0, 64);
            }
            GC.Collect();
            Trace(60, round + 1, Handles());
        }
    }

    public static int Main()
    {
        try { return Run(); }
        catch (Exception error)
        {
            var text = Encoding.UTF8.GetBytes(error.Message);
            Message(text, text.Length);
            throw;
        }
    }

#if QUALIFY_LOADER
    [DllImport("nilframework", EntryPoint = "g491_wait_loader_command", CallingConvention = CallingConvention.Cdecl)]
    private static extern int WaitLoaderCommand(int milliseconds);
#endif

#if QUALIFY_UARTERROR
    // Peer-assisted: an external 3.3 V USB-UART adapter drives PA10. The host
    // helper sends a burst at the wrong baud rate after stage 210 and a known
    // pattern at 115200 after stage 211. A reported line error must not disable
    // the port: the pattern is read on the same open SerialPort.
    [DllImport("nilframework", EntryPoint = "g491_rx_level", CallingConvention = CallingConvention.Cdecl)]
    private static extern int RxLevel();

    private static void UartLineErrors()
    {
        using var serial = new SerialPort("COM1", 115200);
        serial.ReadTimeout = 50;serial.WriteTimeout = 500;
        serial.Open();
        var scratch = new byte[64];
        int errors = 0, garbage = 0, lows = 0;
        Trace(210, RxLevel(), 0);
        long began = Scheduler.NowTicks, last = began;
        while (Scheduler.NowTicks - began < 300000000)
        {
            try { garbage += serial.Read(scratch, 0, scratch.Length);last = Scheduler.NowTicks; }
            catch (System.IO.IOException) { errors++;last = Scheduler.NowTicks; }
            catch (TimeoutException) { if (errors > 0 && Scheduler.NowTicks - last > 5000000) break; }
            // The peer also holds a one-second break: a wired line must be seen low.
            for (int sample = 0; sample < 64; sample++) if (RxLevel() == 0) lows++;
        }
        Trace(214, lows, RxLevel());
        Trace(211, errors, garbage);
        Require(errors > 0, 210);
        serial.ReadTimeout = 15000;
        var received = new byte[32];int count = 0;
        while (count < received.Length) count += serial.Read(received, count, received.Length - count);
        for (int i = 0; i < received.Length; i++) Require(received[i] == (byte)(0x30 + i), 211);
        Trace(212, count, errors);
        // The port also still accepts a reconfiguration and stays usable.
        serial.Close();serial.BaudRate = 57600;serial.Open();serial.Close();
        Trace(213, 1, 0);
    }
#endif

#if QUALIFY_I2CSTUCK
    [DllImport("nilframework", EntryPoint = "g491_sda_level", CallingConvention = CallingConvention.Cdecl)]
    private static extern int SdaLevel();

    // Waits until SDA has held the requested level for 300 ms.
    private static bool WaitSda(int level, int seconds)
    {
        long deadline = Scheduler.NowTicks + (long)seconds * 10000000, since = -1;
        while (Scheduler.NowTicks < deadline)
        {
            if (SdaLevel() != level) since = -1;
            else if (since < 0) since = Scheduler.NowTicks;
            else if (Scheduler.NowTicks - since >= 3000000) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    // Operator-assisted: LD2 on = short D14 (PB9, SDA) to GND; LD2 off = remove
    // the short. A real target holding SDA low is replaced by that wire.
    private static void I2cStuckBus()
    {
        using var controller = new GpioController();
        using var led = controller.OpenPin(Led, PinMode.Output);
        led.Write(PinValue.Low);
        var bytes = new byte[3];
        using (var sensor = I2cDevice.Create(new I2cConnectionSettings(1, 0x1e)))
        {
            HmcIdentity(sensor, 190);
            Require(SdaLevel() == 1, 192);
            led.Write(PinValue.High);Trace(190, 60, 0);
            Require(WaitSda(0, 60), 193);
            Trace(191, I2cActivity(), SdaLevel());
            // The transfer cannot run; it must still end and release its buffers.
            long began = Scheduler.NowTicks;int outcome = 0;
            var pending = sensor.WriteReadAsync(new SpanByte(new byte[] { 10 }), new SpanByte(bytes), 500);
            while (!pending.IsCompleted && Scheduler.NowTicks - began < 50000000) Scheduler.RunOnce(1);
            int milliseconds = (int)((Scheduler.NowTicks - began) / 10000);
            Trace(192, pending.IsCompleted ? 1 : 0, milliseconds);
            Require(pending.IsCompleted, 194);
            try { var ended = pending.GetAwaiter().GetResult();outcome = 10 + (int)ended.Status;Require(ended.Status != I2cTransferStatus.FullTransfer, 195); }
            catch (TimeoutException) { outcome = 2; }
            catch (OperationCanceledException) { outcome = 3; }
            catch (InvalidOperationException) { outcome = 4; }
            Trace(193, outcome, SdaLevel());
            Require(SdaLevel() == 0, 196);
            ReleasedBuffers(bytes, 197);
            // The bus is quarantined: a further transfer fails promptly, it does not hang.
            began = Scheduler.NowTicks;int blocked = 0;
            try { var next = sensor.WriteRead(new SpanByte(new byte[] { 10 }), new SpanByte(bytes));blocked = 10 + (int)next.Status;Require(next.Status != I2cTransferStatus.FullTransfer, 199); }
            catch (InvalidOperationException) { blocked = 4; }
            Trace(194, blocked, (int)((Scheduler.NowTicks - began) / 10000));
            Require(Scheduler.NowTicks - began < 20000000, 200);
            led.Write(PinValue.Low);Trace(195, 60, 0);
            Require(WaitSda(1, 60), 201);
        }
        // Closing the last device clears the quarantine; reopening recovers the bus.
        for (int round = 0; round < 4; round++)
        {
            using var sensor = I2cDevice.Create(new I2cConnectionSettings(1, 0x1e));
            HmcIdentity(sensor, 202);
            var again = sensor.WriteReadAsync(new SpanByte(new byte[] { 10 }), new SpanByte(bytes), 1000);
            Wait(again);
            var result = again.GetAwaiter().GetResult();
            Require(result.Status == I2cTransferStatus.FullTransfer && bytes[0] == 0x48 && bytes[1] == 0x34 && bytes[2] == 0x33, 204);
            Trace(196, round + 1, I2cActivity());
        }
        ReleasedBuffers(bytes, 205);
    }
#endif

    private static int Run()
    {
        Trace(1, 0, 0);
#if QUALIFY_UART
        UartLoopback();
#elif QUALIFY_SPI
        SpiLoopback();
#elif QUALIFY_IRQ
        IrqDebounce();
#elif QUALIFY_ANALOG
        AnalogLoopback();
#elif QUALIFY_RECOVERY
        SpiRecovery();
#elif QUALIFY_I2C
        I2cPeer();
#elif QUALIFY_ADSIRQ
        AdsIrqQualification();
#elif QUALIFY_ADS1115
        Ads1115Qualification();
#elif QUALIFY_GY273
        Gy273();
#elif QUALIFY_COEXISTENCE
        CoexistenceSoak();
#elif QUALIFY_SOAK
        Gy273Soak();
#elif QUALIFY_I2CFAULT
        I2cFaults();
#elif QUALIFY_I2CSTUCK
        I2cStuckBus();
#elif QUALIFY_UARTERROR
        UartLineErrors();
#elif QUALIFY_LOADER
        // Stage 220 tells the host that the firmware now accepts the command
        // byte; the call does not return when the command arrives.
        Trace(220, 60, 0);
        Require(WaitLoaderCommand(60000) == 0, 220);
        Trace(221, 0, 0);
#else
        using (var controller = new GpioController())
        {
            for (int round = 0; round < 3; round++)
            {
                using var led = controller.OpenPin(Led, PinMode.Output);
                for (int pulse = 0; pulse < 4; pulse++)
                {
                    var cell = new Cell { Value = round * 4 + pulse };
                    led.Write(PinValue.High);
                    GC.Collect();
                    Require(led.Read() == PinValue.High && cell.Value == round * 4 + pulse, 1);
                    Thread.Sleep(200);
                    led.Write(PinValue.Low);
                    Require(led.Read() == PinValue.Low, 2);
                    Thread.Sleep(200);
                }
                Trace(10, round + 1, 4);
            }
            Require(!controller.IsPinOpen(Led), 3);
#if QUALIFY_BUTTON
            using var button = controller.OpenPin(Button, PinMode.Input);
            button.DebounceTimeout = TimeSpan.FromMilliseconds(50);
            Require(button.DebounceTimeout.Ticks == 500000, 11);
            button.ValueChanged += Changed;
            Trace(20, 60, (int)button.Read());
            long start = Scheduler.NowTicks;
            while (Scheduler.NowTicks - start < 600000000 && edges < 6)
            {
                Scheduler.RunOnce();
                GC.Collect();
                Thread.Sleep(1);
            }
            button.ValueChanged -= Changed;
            Trace(22, edges, Scheduler.DroppedGpioEvents);
            Require(edges >= 2 && Scheduler.DroppedGpioEvents == 0, 12);
#endif
        }
#endif
        GC.Collect();
        Trace(99, 255, 0);
        return 255;
    }
}

using System;
using System.Device.Gpio;
using System.Device.Spi;
using System.Device.I2c;
using System.Device.Adc;
using System.Device.Pwm;
using System.IO.Ports;
using NilFramework.Hardware;
namespace NilFramework.Samples.Nrf54Peripherals;
public static class Program
{
    // Fixture pins come from the matched Zephyr overlay. Running this entry
    // needs SPI/UART loopbacks and an I2C responder; it is not a wiring-free test.
    public static int Run()
    {
        if (nanoFramework.Runtime.Native.SystemInfo.Platform != "NRF54L15") return 6;
        using var gpio = new GpioController();
        using var led = gpio.OpenPin(Pins.P2_09, PinMode.Output);
        led.Write(PinValue.High);
        led.Write(PinValue.Low);
        byte[] tx = new byte[] { 1, 17, 128, 255 }, rx = new byte[4];
        using (var spi = SpiDevice.Create(new SpiConnectionSettings(0, Pins.P1_03) { ClockFrequency = 1000000 }))
        {
            spi.TransferFullDuplex(new SpanByte(tx), new SpanByte(rx));
            for (int i = 0; i < tx.Length; i++) if (tx[i] != rx[i]) return 1;
        }
        using (var i2c = I2cDevice.Create(new I2cConnectionSettings(0, 0x48)))
        {
            var result = i2c.WriteRead(new SpanByte(new byte[] { 0 }), new SpanByte(rx));
            if (result.Status != I2cTransferStatus.FullTransfer || result.BytesTransferred != 5) return 2;
        }
        var adc = new AdcController();
        using (var input = adc.OpenChannel(0))
        using (var pwm = PwmChannel.CreateFromPin(Pins.P1_10, 1000, 0))
        {
            double ratio = input.ReadRatio();
            if (ratio < 0 || ratio > 1) return 3;
            pwm.DutyCycle = ratio;
            pwm.Start();
            pwm.Stop();
        }
        using var serial = new SerialPort("COM1", 115200);
        serial.ReadTimeout = 100;
        serial.WriteTimeout = 100;
        serial.Open();
        serial.Write(tx, 0, tx.Length);
        if (serial.Read(rx, 0, rx.Length) != rx.Length) return 4;
        for (int i = 0; i < tx.Length; i++) if (tx[i] != rx[i]) return 5;
        return 255;
    }
}

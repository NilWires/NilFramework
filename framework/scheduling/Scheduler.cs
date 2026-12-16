using System;

namespace NilFramework.Scheduling
{
    public static partial class Scheduler
    {
        private static readonly System.Threading.Timer?[] timers = new System.Threading.Timer?[16];
        private static bool pumping,
            preferTimer;
        internal static bool IsPumping => pumping;
        internal delegate bool SerialPump();
        internal static SerialPump? SerialService;
        internal delegate bool NativePump();
        internal static NativePump? NativeEventService;

        internal static void PrepareNativeEvents() { }

        private static bool preferNative;

        internal static void PrepareSerial() { }

        private static bool preferSerial;
        private static int timerCursor;
        private static int additionalTurn;

        static partial void RunAdditional(ref bool did);

        private static long utcEpoch = 621355968000000000L;
        internal static long UtcNowTicks => checked(utcEpoch + NowTicks);

        public static void SetUtcNow(System.DateTime value)
        {
            utcEpoch = checked(value.Ticks - NowTicks);
        }

        public static long NowTicks => Clock();
        public static int DroppedGpioEvents => Dropped();

        internal static void Add(System.Threading.Timer timer)
        {
            for (int i = 0; i < timers.Length; i++)
                if (timers[i] == null)
                {
                    timers[i] = timer;
                    return;
                }
            throw new InvalidOperationException("Timer capacity exceeded (16).");
        }

        internal static void Remove(System.Threading.Timer timer)
        {
            for (int i = 0; i < timers.Length; i++)
                if (timers[i] == timer)
                {
                    timers[i] = null;
                    return;
                }
        }

        private static bool FireTimer()
        {
            long now = NowTicks;
            for (int visited = 0; visited < timers.Length; visited++)
            {
                int index = timerCursor;
                timerCursor = (timerCursor + 1) % timers.Length;
                var timer = timers[index];
                if (timer != null && timer.Fire(now))
                    return true;
            }
            return false;
        }

        private static bool DispatchGpio()
        {
            int status = Poll(out int pin, out int edge, out int generation, out long timestamp);
            if (status < 0)
                throw new InvalidOperationException("GPIO IRQ adapter failed.");
            if (status == 0)
                return false;
            System.Device.Gpio.GpioPin.Dispatch(pin, edge, generation, timestamp);
            return true;
        }

        public static int RunOnce(int budget = 32)
        {
            if (budget < 1)
                throw new ArgumentOutOfRangeException("budget");
            if (pumping)
                throw new InvalidOperationException("Scheduler cannot be reentered.");
            pumping = true;
            int completed = 0;
            try
            {
                while (completed < budget)
                {
                    bool timerFirst = preferTimer;
                    preferTimer = !preferTimer;
                    additionalTurn = (additionalTurn + 1) % 3;
                    bool nativeFirst = preferNative;
                    preferNative = !preferNative;
                    bool did = nativeFirst && PollNativeSource(),
                        additionalFirst = additionalTurn == 0;
                    bool serialFirst = preferSerial;
                    preferSerial = !preferSerial;
                    if (!did && serialFirst && SerialService != null)
                        did = SerialService();
                    if (!did && additionalFirst)
                        RunAdditional(ref did);
                    if (!did)
                        did = timerFirst ? FireTimer() || DispatchGpio() : DispatchGpio() || FireTimer();
                    if (!did && !additionalFirst)
                        RunAdditional(ref did);
                    if (!did && !serialFirst && SerialService != null)
                        did = SerialService();
                    if (!did && !nativeFirst)
                        did = PollNativeSource();
                    if (!did)
                        break;
                    completed++;
                }
                return completed;
            }
            finally
            {
                pumping = false;
            }
        }
    }
}

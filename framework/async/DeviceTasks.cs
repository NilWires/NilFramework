using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NilFramework.Interop;

namespace NilFramework.Devices
{
    internal delegate void TaskCompletion(int ticket, int state, int result, int count);

    internal struct OperationResult
    {
        internal DeviceOperationState State;
        internal int Result,
            Count;
    }

    internal sealed class DeviceTask
    {
        private readonly DeviceOperation operation;
        private readonly CancellationToken cancellation;
        private readonly long deadline;
        private readonly TaskCompletionSource<OperationResult> promise = new TaskCompletionSource<OperationResult>();
        private readonly TimeoutException timeout = new TimeoutException("Device operation timed out.");
        private readonly TaskCanceledException canceled = new TaskCanceledException();
        private readonly InvalidOperationException invalid = new InvalidOperationException("Invalid async completion.");
        private NativeCallback? callback;
        private Exception? backendError;
        private bool done,
            cancelRequested,
            timeoutRequested,
            finished;
        private int nativeState,
            nativeResult,
            nativeCount;
        private static readonly DeviceTask?[] pending = new DeviceTask?[4];

        private DeviceTask(DeviceOperation operation, int milliseconds, CancellationToken cancellation)
        {
            this.operation = operation;
            this.cancellation = cancellation;
            deadline =
                milliseconds < 0
                    ? long.MaxValue
                    : checked(NilFramework.Scheduling.Scheduler.NowTicks + (long)milliseconds * 10000);
        }

        internal static Task<OperationResult> Start(
            DeviceOperation operation,
            int milliseconds,
            CancellationToken cancellation
        )
        {
            if (milliseconds < -1)
                throw new ArgumentOutOfRangeException("milliseconds");
            int slot = -1;
            for (int i = 0; i < pending.Length; i++)
                if (pending[i] == null)
                {
                    slot = i;
                    break;
                }
            if (slot < 0)
                throw new InvalidOperationException("Async task device capacity exceeded (4).");
            var source = new DeviceTask(operation, milliseconds, cancellation);
            source.callback = NativeCallback.RegisterMarshalled<TaskCompletion>(new TaskCompletion(source.Ready));
            try
            {
                if (Watch(operation.Ticket, source.callback.Token) < 0)
                    throw new InvalidOperationException("Cannot watch device operation.");
            }
            catch
            {
                source.callback.Dispose();
                throw;
            }
            pending[slot] = source;
            return source.promise.Task;
        }

        private void Ready(int ticket, int state, int result, int count)
        {
            if (done)
                return;
            if (ticket != operation.Ticket)
                throw invalid;
            nativeState = state;
            nativeResult = result;
            nativeCount = count;
            done = true;
        }

        private void Finish()
        {
            if (finished)
                return;
            if (!done)
                throw invalid;
            finished = true;
            try
            {
                if (Unwatch(operation.Ticket) < 0)
                    throw invalid;
                if (callback != null)
                {
                    callback.Dispose();
                    callback = null;
                }
                operation.Dispose();
            }
            catch (Exception error)
            {
                // Native handles retain buffers if shutdown/release is unconfirmed.
                // Fault this Task once; never poison the cooperative scheduler.
                promise.TrySetException(error);
                return;
            }
            if (backendError != null)
            {
                promise.TrySetException(backendError);
                return;
            }
            if (cancelRequested || nativeState == 3 && !timeoutRequested)
                promise.Task.Complete(3, canceled);
            else if (timeoutRequested)
                promise.TrySetException(timeout);
            else if ((nativeState != 1 && nativeState != 2) || nativeCount < 0)
                promise.TrySetException(invalid);
            else
                promise.TrySetResult(
                    new OperationResult
                    {
                        State = (DeviceOperationState)nativeState,
                        Result = nativeResult,
                        Count = nativeCount,
                    }
                );
        }

        internal static void Pump(ref bool did)
        {
            int delivered = PumpNative();
            if (delivered < 0)
                throw new InvalidOperationException("Native completion dispatcher failed.");
            if (delivered != 0)
                did = true;
            for (int i = 0; i < pending.Length; i++)
            {
                var source = pending[i];
                if (source == null)
                    continue;
                bool cancel = !source.done && source.cancellation.IsCancellationRequested;
                bool timeout = !source.done && NilFramework.Scheduling.Scheduler.NowTicks >= source.deadline;
                if (!source.done && !source.cancelRequested && !source.timeoutRequested && (cancel || timeout))
                {
                    source.cancelRequested = cancel;
                    source.timeoutRequested = !cancel && timeout;
                    try
                    {
                        source.operation.Cancel();
                    }
                    catch (Exception error)
                    {
                        source.backendError = error;
                        source.done = true;
                    }
                    did = true;
                }
                // Cancellation is a request: the watch owns buffers until quiescence.
                if (source.done)
                {
                    pending[i] = null;
                    did = true;
                    source.Finish();
                }
            }
        }

        [DllImport("nilframework", EntryPoint = "hex_tasks_watch", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Watch(int ticket, int token);

        [DllImport("nilframework", EntryPoint = "hex_tasks_unwatch", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Unwatch(int ticket);

        [DllImport("nilframework", EntryPoint = "hex_tasks_pump", CallingConvention = CallingConvention.Cdecl)]
        private static extern int PumpNative();
    }
}

namespace NilFramework.Scheduling
{
    public static partial class Scheduler
    {
        static partial void PollDeviceTasks(ref bool did)
        {
            NilFramework.Devices.DeviceTask.Pump(ref did);
        }
    }
}

namespace System.Device.Spi
{
    public partial class SpiDevice
    {
        private static async Task AwaitTransfer(
            NilFramework.Devices.DeviceOperation operation,
            int maximum,
            int timeout,
            CancellationToken cancellation
        )
        {
            using (operation)
            {
                var result = await NilFramework.Devices.DeviceTask.Start(operation, timeout, cancellation);
                if (
                    result.State != NilFramework.Devices.DeviceOperationState.Completed
                    || result.Result < 0
                    || result.Count != maximum
                )
                    throw new InvalidOperationException("SPI async transfer failed.");
            }
        }

        private static Task OwnTransfer(
            NilFramework.Devices.DeviceOperation operation,
            int maximum,
            int timeout,
            CancellationToken cancellation
        )
        {
            try
            {
                return AwaitTransfer(operation, maximum, timeout, cancellation);
            }
            catch
            {
                operation.Dispose();
                throw;
            }
        }

        private static void ValidateAsync(int timeout, CancellationToken token)
        {
            if (timeout < -1)
                throw new ArgumentOutOfRangeException("timeoutMilliseconds");
            token.ThrowIfCancellationRequested();
        }

        public Task TransferFullDuplexAsync(
            SpanByte write,
            SpanByte read,
            int timeoutMilliseconds = -1,
            CancellationToken cancellationToken = default
        )
        {
            ValidateAsync(timeoutMilliseconds, cancellationToken);
            return OwnTransfer(
                BeginTransferFullDuplex(write, read),
                write.Length,
                timeoutMilliseconds,
                cancellationToken
            );
        }

        public Task WriteAsync(
            SpanByte write,
            int timeoutMilliseconds = -1,
            CancellationToken cancellationToken = default
        )
        {
            ValidateAsync(timeoutMilliseconds, cancellationToken);
            return OwnTransfer(BeginWrite(write), write.Length, timeoutMilliseconds, cancellationToken);
        }

        public Task ReadAsync(
            SpanByte read,
            int timeoutMilliseconds = -1,
            CancellationToken cancellationToken = default
        )
        {
            ValidateAsync(timeoutMilliseconds, cancellationToken);
            return OwnTransfer(BeginRead(read), read.Length, timeoutMilliseconds, cancellationToken);
        }
    }
}

namespace System.Device.I2c
{
    public partial class I2cDevice
    {
        private static async Task<I2cTransferResult> AwaitTransfer(
            NilFramework.Devices.DeviceOperation operation,
            int maximum,
            int timeout,
            CancellationToken cancellation
        )
        {
            using (operation)
            {
                var result = await NilFramework.Devices.DeviceTask.Start(operation, timeout, cancellation);
                if (
                    result.Result < 0
                    || result.Result > 4
                    || result.Count > maximum
                    || (result.Result == 1 && result.Count != maximum)
                )
                    throw new InvalidOperationException("Invalid I2C async result.");
                return new I2cTransferResult(result.Count, (I2cTransferStatus)result.Result);
            }
        }

        private static Task<I2cTransferResult> OwnTransfer(
            NilFramework.Devices.DeviceOperation operation,
            int maximum,
            int timeout,
            CancellationToken cancellation
        )
        {
            try
            {
                return AwaitTransfer(operation, maximum, timeout, cancellation);
            }
            catch
            {
                operation.Dispose();
                throw;
            }
        }

        private static void ValidateAsync(int timeout, CancellationToken token)
        {
            if (timeout < -1)
                throw new ArgumentOutOfRangeException("timeoutMilliseconds");
            token.ThrowIfCancellationRequested();
        }

        public Task<I2cTransferResult> WriteReadAsync(
            SpanByte write,
            SpanByte read,
            int timeoutMilliseconds = -1,
            CancellationToken cancellationToken = default
        )
        {
            ValidateAsync(timeoutMilliseconds, cancellationToken);
            if (write.Length > int.MaxValue - read.Length)
                throw new ArgumentOutOfRangeException("buffer");
            return OwnTransfer(
                BeginWriteRead(write, read),
                write.Length + read.Length,
                timeoutMilliseconds,
                cancellationToken
            );
        }

        public Task<I2cTransferResult> WriteAsync(
            SpanByte write,
            int timeoutMilliseconds = -1,
            CancellationToken cancellationToken = default
        )
        {
            ValidateAsync(timeoutMilliseconds, cancellationToken);
            return OwnTransfer(BeginWrite(write), write.Length, timeoutMilliseconds, cancellationToken);
        }

        public Task<I2cTransferResult> ReadAsync(
            SpanByte read,
            int timeoutMilliseconds = -1,
            CancellationToken cancellationToken = default
        )
        {
            ValidateAsync(timeoutMilliseconds, cancellationToken);
            return OwnTransfer(BeginRead(read), read.Length, timeoutMilliseconds, cancellationToken);
        }
    }
}

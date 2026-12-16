using System;

namespace System
{
    public class OperationCanceledException : Exception
    {
        public System.Threading.CancellationToken CancellationToken { get; }

        public OperationCanceledException()
            : base("Operation was canceled.") { }

        public OperationCanceledException(string message)
            : base(message) { }

        public OperationCanceledException(System.Threading.CancellationToken token)
            : this("Operation was canceled.", null, token) { }

        public OperationCanceledException(string message, Exception? inner, System.Threading.CancellationToken token)
            : base(message, inner)
        {
            CancellationToken = token;
        }
    }

    public class AggregateException : Exception
    {
        public sealed class ExceptionCollection
        {
            private readonly Exception[] items;

            internal ExceptionCollection(Exception[] errors)
            {
                items = new Exception[errors.Length];
                for (int i = 0; i < items.Length; i++)
                {
                    if (errors[i] == null)
                        throw new ArgumentException("An exception is null.");
                    items[i] = errors[i];
                }
            }

            public int Count => items.Length;
            public Exception this[int index] => items[index];
        }

        public ExceptionCollection InnerExceptions { get; }

        public AggregateException(Exception inner)
            : this(new Exception[] { inner }) { }

        public AggregateException(params Exception[] errors)
            : base("One or more errors occurred.", First(errors))
        {
            InnerExceptions = new ExceptionCollection(errors);
        }

        private static Exception? First(Exception[] errors)
        {
            if (errors == null)
                throw new ArgumentNullException("errors");
            return errors.Length == 0 ? null : errors[0];
        }
    }
}

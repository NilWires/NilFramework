using System;
using System.Collections;
using System.Collections.Generic;

namespace System
{
    public class ArrayTypeMismatchException : SystemException
    {
        public ArrayTypeMismatchException()
            : base("Attempted to access an element as a type incompatible with the array.") { }
    }
}

namespace NilFramework.CompilerServices
{
    internal static class CovariantArrayInterfaces<TActual, TView>
        where TActual : class
        where TView : class
    {
        public static int get_Count(TActual[] array) => array.Length;

        public static bool get_IsReadOnly(TActual[] array) => true;

        public static TView get_Item(TActual[] array, int index)
        {
            if ((uint)index >= (uint)array.Length)
                throw new ArgumentOutOfRangeException(nameof(index));
            return (TView)(object)array[index];
        }

        public static void set_Item(TActual[] array, int index, TView value)
        {
            // Check index before the value, matching the SZArray helper contract.
            if ((uint)index >= (uint)array.Length)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (value != null && !(value is TActual))
                throw new ArrayTypeMismatchException();
            array[index] = (TActual)(object?)value!;
        }

        public static int IndexOf(TActual[] array, TView value)
        {
            for (int i = 0; i < array.Length; i++)
                if (object.Equals(array[i], value))
                    return i;
            return -1;
        }

        public static bool Contains(TActual[] array, TView value) => IndexOf(array, value) >= 0;

        public static void CopyTo(TActual[] array, TView[] destination, int index)
        {
            Array.Copy(array, 0, destination, index, array.Length);
        }

        public static void Add(TActual[] array, TView value) => throw new NotSupportedException();

        public static void Clear(TActual[] array) => throw new NotSupportedException();

        public static bool Remove(TActual[] array, TView value) => throw new NotSupportedException();

        public static void Insert(TActual[] array, int index, TView value) => throw new NotSupportedException();

        public static void RemoveAt(TActual[] array, int index) => throw new NotSupportedException();

        public static IEnumerator<TView> GetEnumerator(TActual[] array) => new Enumerator(array);

        private sealed class Enumerator : IEnumerator<TView>
        {
            private readonly TActual[] array;
            private int index = -1;

            public Enumerator(TActual[] array)
            {
                this.array = array;
            }

            public TView Current =>
                index >= 0 && index < array.Length
                    ? (TView)(object)array[index]
                    : throw new InvalidOperationException();
            object? IEnumerator.Current => Current;

            public bool MoveNext()
            {
                if (index < array.Length)
                    index++;
                return index < array.Length;
            }

            public void Reset()
            {
                index = -1;
            }

            public void Dispose() { }
        }
    }
}

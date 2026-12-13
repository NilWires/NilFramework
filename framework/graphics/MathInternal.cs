// Copyright (c) NilWires Sp. z o.o.
// Licensed under the MIT license. See the LICENSE file in the project root.

namespace System
{
    // The graphics sources of .NET nanoFramework use this helper of its core library.
    internal static class MathInternal
    {
        internal static int Min(int left, int right) => left < right ? left : right;
        internal static int Max(int left, int right) => left > right ? left : right;
        internal static int Abs(int value) => value < 0 ? -value : value;
    }
}

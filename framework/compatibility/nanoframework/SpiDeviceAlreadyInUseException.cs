// Copyright (c) .NET Foundation and Contributors.
// Licensed under the MIT license; see THIRD-PARTY-NOTICES.txt.
namespace System.Device.Spi;

/// <summary>A live SPI device already owns this bus and chip-select pair.</summary>
[System.Serializable]
public class SpiDeviceAlreadyInUseException:System.Exception
{
    public override string ToString()=>base.Message;
}

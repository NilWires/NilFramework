using System.IO.Ports;
using System.Text;
using System.Text.Json;

namespace NilFramework.Device;

/// <summary>A byte stream to the debug agent of running firmware.</summary>
internal interface IAgentLink : IDisposable
{
    void Write(ReadOnlySpan<byte> data);

    /// <summary>One byte, or -1 when nothing arrived within a short poll interval.</summary>
    int ReadByte();
    void DiscardInput();
}

internal sealed class SerialLink : IAgentLink
{
    private readonly SerialPort port;

    public SerialLink(string name, Parity parity = Parity.None)
    {
        port = new SerialPort(name, 115200, parity, 8, StopBits.One)
        {
            ReadTimeout = 100,
            WriteTimeout = 3000,
            DtrEnable = true,
            RtsEnable = true,
        };
        try
        {
            port.Open();
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or ArgumentException)
        {
            port.Dispose();
            throw new DeviceException($"The serial port {name} could not be opened: {error.Message}");
        }
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        byte[] bytes = data.ToArray();
        port.Write(bytes, 0, bytes.Length);
    }

    public int ReadByte()
    {
        try
        {
            return port.ReadByte();
        }
        catch (TimeoutException)
        {
            return -1;
        }
    }

    public void DiscardInput() => port.DiscardInBuffer();

    public void Dispose()
    {
        // The port disappears while firmware restarts into its loader; closing it then fails.
        try
        {
            port.Dispose();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed record Identification(string Status, string Port, JsonElement? Identity, string? Reason);

/// <summary>
/// The part of the agent's remote protocol the device workflow needs: who the firmware is, and
/// a restart into the chip's loader. Every function talks to exactly the port the caller names.
/// </summary>
internal static class Agent
{
    public static Func<string, IAgentLink> Open = name => new SerialLink(name);

    /// <summary>The same port with even parity, which the serial loader in the chip's system memory uses.</summary>
    public static Func<string, IAgentLink> OpenForChipLoader = name => new SerialLink(name, Parity.Even);

    public static byte[] Packet(string text)
    {
        byte[] body = Encoding.ASCII.GetBytes(text);
        int sum = 0;
        foreach (byte value in body)
            sum += value;
        return [(byte)'$', .. body, (byte)'#', .. Encoding.ASCII.GetBytes((sum & 255).ToString("x2"))];
    }

    /// <summary>One checksummed packet, or null when the port stays silent.</summary>
    public static byte[]? Reply(IAgentLink link, double seconds = 3, bool acknowledge = true)
    {
        long deadline = Environment.TickCount64 + (long)(seconds * 1000);
        var body = new List<byte>();
        bool active = false;
        while (Environment.TickCount64 < deadline)
        {
            int value = link.ReadByte();
            if (value < 0)
                continue;
            if (value == '$')
            {
                body.Clear();
                active = true;
            }
            else if (active && value == '#')
            {
                int high = ReadWithin(link, deadline),
                    low = ReadWithin(link, deadline);
                if (
                    high < 0
                    || low < 0
                    || !TryHex((char)high, (char)low, out int checksum)
                    || checksum != (body.Sum(b => b) & 255)
                )
                    throw new DeviceException("Corrupted reply from the device");
                if (acknowledge)
                    link.Write("+"u8);
                return body.ToArray();
            }
            else if (active)
            {
                body.Add((byte)value);
                if (body.Count > 2048)
                    throw new DeviceException("Oversized reply from the device");
            }
        }
        return null;
    }

    private static int ReadWithin(IAgentLink link, long deadline)
    {
        while (Environment.TickCount64 < deadline + 500)
        {
            int value = link.ReadByte();
            if (value >= 0)
                return value;
        }
        return -1;
    }

    private static bool TryHex(char high, char low, out int value) =>
        int.TryParse([high, low], System.Globalization.NumberStyles.HexNumber, null, out value);

    /// <summary>Ask running NilFramework firmware for its identity. Read-only for the device.</summary>
    public static Identification Identify(string port)
    {
        using IAgentLink link = Open(port);
        link.DiscardInput();
        link.Write(Packet("qNilFrameworkInfo"));
        byte[]? raw = Reply(link);
        try
        {
            if (raw is null)
                return new Identification("silent", port, null, "No NilFramework firmware answered on this port");
            JsonElement identity;
            try
            {
                identity = JsonDocument.Parse(Convert.FromHexString(Encoding.ASCII.GetString(raw))).RootElement.Clone();
            }
            catch (Exception error) when (error is FormatException or JsonException)
            {
                return new Identification(
                    "unknown",
                    port,
                    null,
                    "The device answered, but not with a NilFramework identity"
                );
            }
            if (
                identity.ValueKind != JsonValueKind.Object
                || !identity.TryGetProperty("boardId", out JsonElement board)
                || string.IsNullOrEmpty(board.GetString())
            )
                return new Identification("unknown", port, null, "The firmware carries no board identity");
            if (identity.TryGetProperty("mode", out JsonElement mode) && mode.GetString() == "booter")
                return new Identification("booter", port, identity, "The board is in the NilFramework bootloader");
            return new Identification("firmware", port, identity, null);
        }
        finally
        {
            // Detach, so the program continues instead of waiting for a debugger.
            try
            {
                link.Write(Packet("D"));
                Reply(link, .5);
            }
            catch (Exception error)
                when (error is IOException or DeviceException or InvalidOperationException or TimeoutException) { }
        }
    }

    /// <summary>Ask the firmware to restart into the loader of its chip.</summary>
    public static void RestartIntoLoader(string port)
    {
        using IAgentLink link = Open(port);
        link.DiscardInput();
        link.Write(Packet("qRcmd," + Convert.ToHexString("ha-loader"u8).ToLowerInvariant()));
        // No acknowledgement: the firmware is already restarting, and a serial chip loader
        // would take that byte for its baud-rate measurement and lock a wrong rate.
        byte[]? reply = Reply(link, acknowledge: false);
        if (reply is null || !reply.AsSpan().SequenceEqual("OK"u8))
            throw new DeviceException(
                "The firmware did not accept the restart into its bootloader; nothing was erased"
            );
    }
}

/// <summary>What the board prints on its serial port, copied as it arrives.</summary>
internal static class Logs
{
    /// <summary>Runs until the process is interrupted or the port disappears.</summary>
    public static void Copy(string name, Stream output)
    {
        using var port = new SerialPort(name, 115200, Parity.None, 8, StopBits.One) { ReadTimeout = 200 };
        try
        {
            port.Open();
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or ArgumentException)
        {
            throw new DeviceException($"The serial port {name} could not be opened: {error.Message}");
        }
        byte[] buffer = new byte[4096];
        while (true)
        {
            int count;
            try
            {
                count = port.Read(buffer, 0, buffer.Length);
            }
            catch (TimeoutException)
            {
                continue;
            }
            catch (Exception error)
                when (error is IOException or InvalidOperationException or OperationCanceledException)
            {
                throw new DeviceException($"The serial port {name} was disconnected");
            }
            output.Write(buffer, 0, count);
            output.Flush();
        }
    }
}

/// <summary>Which connection the debug agent of an STM32 Debug build uses.</summary>
internal static class Stm32Agent
{
    /// <summary>Boards whose agent runs on the chip's own USB port.</summary>
    private static readonly HashSet<string> UsbBoards = ["sparkfun-thing-plus-stm32", "stm32h743-dev"];

    /// <summary>"uart" (console UART), "usb" (the chip's USB port as a serial port) or null.</summary>
    public static string? Transport(string board, string? family) =>
        family switch
        {
            "G4" => "uart",
            "F4" or "H7" when UsbBoards.Contains(board) => "usb",
            _ => null,
        };
}

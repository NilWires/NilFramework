using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NilFramework.Device;

/// <summary>
/// The canonical JSON form that build reports, profile locks and identities are hashed in:
/// keys sorted, no insignificant whitespace, non-ASCII kept as is, one trailing line feed.
/// It has to match the form the build writes byte for byte, or every build would look stale.
/// </summary>
internal static class CanonicalJson
{
    public static byte[] Bytes(JsonElement value)
    {
        var text = new StringBuilder();
        Write(text, value);
        text.Append('\n');
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    public static string Sha256(JsonElement value) => Hashes.Hex(SHA256.HashData(Bytes(value)));

    /// <summary>Canonical bytes of an object built in code: string keys, string/number/bool/nested values.</summary>
    public static byte[] Bytes(object? value) => Bytes(JsonSerializer.SerializeToElement(value));

    public static string Sha256(object? value) => Hashes.Hex(SHA256.HashData(Bytes(value)));

    private static void Write(StringBuilder text, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                text.Append('{');
                bool first = true;
                foreach (JsonProperty property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!first)
                        text.Append(',');
                    first = false;
                    WriteString(text, property.Name);
                    text.Append(':');
                    Write(text, property.Value);
                }
                text.Append('}');
                break;
            case JsonValueKind.Array:
                text.Append('[');
                int index = 0;
                foreach (JsonElement item in value.EnumerateArray())
                {
                    if (index++ > 0)
                        text.Append(',');
                    Write(text, item);
                }
                text.Append(']');
                break;
            case JsonValueKind.String:
                WriteString(text, value.GetString()!);
                break;
            case JsonValueKind.Number:
                // Only integers occur in the hashed documents; their text is already canonical.
                text.Append(value.GetRawText());
                break;
            case JsonValueKind.True:
                text.Append("true");
                break;
            case JsonValueKind.False:
                text.Append("false");
                break;
            default:
                text.Append("null");
                break;
        }
    }

    private static void WriteString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    text.Append("\\\"");
                    break;
                case '\\':
                    text.Append("\\\\");
                    break;
                case '\n':
                    text.Append("\\n");
                    break;
                case '\r':
                    text.Append("\\r");
                    break;
                case '\t':
                    text.Append("\\t");
                    break;
                case '\b':
                    text.Append("\\b");
                    break;
                case '\f':
                    text.Append("\\f");
                    break;
                default:
                    if (c < 0x20)
                        text.Append("\\u").Append(((int)c).ToString("x4"));
                    else
                        text.Append(c);
                    break;
            }
        }
        text.Append('"');
    }
}

internal static class Hashes
{
    public static string Hex(byte[] data) => Convert.ToHexString(data).ToLowerInvariant();

    public static string File(string path) => Hex(SHA256.HashData(System.IO.File.ReadAllBytes(path)));
}

/// <summary>An error the user can act on; reported as {"result":"fail","message":...} without a stack trace.</summary>
internal sealed class DeviceException(string message) : Exception(message);

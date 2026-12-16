using System;
using System.Text;

namespace NilFramework.CompilerServices;

// Bounded composite layout without culture data or an ICustomFormatter provider.
internal static class CompositeFormatting
{
    // Replaced by the AOT closed-world object formatter. Only reachable boxed
    // numeric/enum types acquire formatter methods; no runtime reflection switch.
    private static string FormatValue(object value, string format) =>
        throw new NotSupportedException("AOT object formatting is required.");

    internal static string Format(string format, object arg0) => Format(format, new object[] { arg0 });

    internal static string Format(string format, object arg0, object arg1) =>
        Format(format, new object[] { arg0, arg1 });

    internal static string Format(string format, object arg0, object arg1, object arg2) =>
        Format(format, new object[] { arg0, arg1, arg2 });

    internal static string Format(string format, object[] args)
    {
        if (format == null)
            throw new ArgumentNullException(nameof(format));
        if (args == null)
            throw new ArgumentNullException(nameof(args));
        var output = new StringBuilder();
        int position = 0;
        while (position < format.Length)
        {
            if (output.Length >= 65535)
                throw new NotSupportedException("Composite output exceeds 65535 characters.");
            char c = format[position++];
            if (c == '}')
            {
                if (position >= format.Length || format[position++] != '}')
                    throw new FormatException("Unmatched composite brace.");
                output.Append('}');
                continue;
            }
            if (c != '{')
            {
                output.Append(c);
                continue;
            }
            if (position < format.Length && format[position] == '{')
            {
                position++;
                output.Append('{');
                continue;
            }
            int index = Number(format, ref position);
            if (index >= args.Length)
                throw new FormatException("Composite argument index exceeds argument count.");
            while (position < format.Length && format[position] == ' ')
                position++;
            int width = 0;
            bool left = false;
            if (position < format.Length && format[position] == ',')
            {
                position++;
                while (position < format.Length && format[position] == ' ')
                    position++;
                if (position < format.Length && format[position] == '-')
                {
                    left = true;
                    position++;
                }
                width = Number(format, ref position);
                while (position < format.Length && format[position] == ' ')
                    position++;
            }
            string specifier = null;
            if (position < format.Length && format[position] == ':')
            {
                position++;
                int start = position;
                while (position < format.Length && format[position] != '}')
                {
                    if (format[position] == '{')
                        throw new FormatException("Nested composite item.");
                    position++;
                }
                if (position != start)
                    specifier = format.Substring(start, position - start);
            }
            if (position >= format.Length || format[position++] != '}')
                throw new FormatException("Unclosed composite item.");
            object argument = args[index];
            string text =
                argument == null ? string.Empty
                : specifier == null ? argument.ToString()
                : FormatValue(argument, specifier);
            if (text == null)
                text = string.Empty;
            int padding = width - text.Length;
            if (padding < 0)
                padding = 0;
            if ((long)output.Length + padding + text.Length > 65535)
                throw new NotSupportedException("Composite output exceeds 65535 characters.");
            if (!left)
                for (int i = 0; i < padding; i++)
                    output.Append(' ');
            output.Append(text);
            if (left)
                for (int i = 0; i < padding; i++)
                    output.Append(' ');
        }
        return output.ToString();
    }

    private static int Number(string text, ref int position)
    {
        if (position >= text.Length || text[position] < '0' || text[position] > '9')
            throw new FormatException("Composite index/width requires digits.");
        int value = 0;
        while (position < text.Length && text[position] >= '0' && text[position] <= '9')
        {
            int digit = text[position++] - '0';
            if (value > 6553 || value == 6553 && digit > 5)
                throw new NotSupportedException("Composite index/width exceeds 65535.");
            value = value * 10 + digit;
        }
        return value;
    }
}

using System;
using System.Globalization;
using System.Text;

namespace MbtlTitleUnlocker
{
    /// <summary>
    /// Endian helpers. The MBTL save mixes little endian (header counters) and
    /// big endian (per character achievement slots), so both are provided.
    /// </summary>
    internal static class Bytes
    {
        public static void CheckBounds(byte[] buffer, long offset, int count)
        {
            if (offset < 0 || offset + count > buffer.Length)
                throw new ArgumentOutOfRangeException("offset",
                    string.Format(CultureInfo.InvariantCulture,
                        "out of range: 0x{0:X} + {1} bytes, file is 0x{2:X} bytes",
                        offset, count, buffer.Length));
        }

        public static int ReadU16BE(byte[] buffer, long offset)
        {
            CheckBounds(buffer, offset, 2);
            return (buffer[offset] << 8) | buffer[offset + 1];
        }

        public static void WriteU16BE(byte[] buffer, long offset, int value)
        {
            CheckBounds(buffer, offset, 2);
            buffer[offset] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 1] = (byte)(value & 0xFF);
        }

        public static long ReadU32LE(byte[] buffer, long offset)
        {
            CheckBounds(buffer, offset, 4);
            return (long)((uint)(
                buffer[offset] |
                (buffer[offset + 1] << 8) |
                (buffer[offset + 2] << 16) |
                (buffer[offset + 3] << 24)));
        }

        public static void WriteU32LE(byte[] buffer, long offset, long value)
        {
            CheckBounds(buffer, offset, 4);
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        public static long ReadLE(byte[] buffer, long offset, int count)
        {
            CheckBounds(buffer, offset, count);
            long value = 0;
            for (int i = 0; i < count && i < 8; i++)
                value |= (long)buffer[offset + i] << (8 * i);
            return value;
        }

        public static void WriteLE(byte[] buffer, long offset, long value, int count)
        {
            CheckBounds(buffer, offset, count);
            for (int i = 0; i < count; i++)
                buffer[offset + i] = (byte)((value >> (8 * i)) & 0xFF);
        }

        public static string Hex(byte[] buffer, long offset, int count)
        {
            StringBuilder sb = new StringBuilder(count * 3);
            for (int i = 0; i < count && offset + i < buffer.Length; i++)
                sb.Append(buffer[offset + i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
            return sb.ToString().TrimEnd();
        }

        public static string Printable(byte[] buffer, long offset, int count)
        {
            StringBuilder sb = new StringBuilder(count);
            for (int i = 0; i < count && offset + i < buffer.Length; i++)
            {
                byte b = buffer[offset + i];
                sb.Append(b >= 32 && b < 127 ? (char)b : '.');
            }
            return sb.ToString();
        }

        /// <summary>Parses "123", "0x1F2" (case insensitive). Throws FormatException.</summary>
        public static long ParseNumber(string text)
        {
            if (text == null) throw new FormatException("number expected, got nothing");
            string s = text.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return long.Parse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return long.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Parses an unsigned value: "0xFFFFFFFFFFFFFFFF" and "18446744073709551615" both work,
        /// which the signed parser cannot represent. Throws FormatException on anything else.
        /// </summary>
        public static ulong ParseUnsigned(string text)
        {
            if (text == null) throw new FormatException("number expected, got nothing");
            string s = text.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                ulong hex;
                if (!ulong.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hex))
                    throw new FormatException("not a valid 64 bit hexadecimal value: " + text);
                return hex;
            }
            ulong value;
            if (!ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                throw new FormatException("not a valid unsigned 64 bit integer: " + text);
            return value;
        }

        public static ulong ReadLEUnsigned(byte[] buffer, long offset, int count)
        {
            CheckBounds(buffer, offset, count);
            ulong value = 0;
            for (int i = 0; i < count && i < 8; i++)
                value |= (ulong)buffer[offset + i] << (8 * i);
            return value;
        }

        public static void WriteLE(byte[] buffer, long offset, ulong value, int count)
        {
            CheckBounds(buffer, offset, count);
            for (int i = 0; i < count; i++)
                buffer[offset + i] = (byte)((value >> (8 * i)) & 0xFF);
        }
    }
}

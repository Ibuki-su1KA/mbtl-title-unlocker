using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace MbtlTitleUnlocker
{
    /// <summary>
    /// MELTY BLOOD: TYPE LUMINA save file (_savedata1.dat).
    ///
    /// Layout:
    ///   cipher[i] = plain[i] XOR keystream[i mod KeyPeriod]
    ///   plain[0x00] = "MB:TL-SaveData " (ASCII, 16 bytes)
    ///   plain[0x10] = u32 version (13 on current builds)
    ///   plain[0x18] = u32 marker 0x1234
    ///   plain[0x1C] = u32 file length
    ///
    /// The keystream is never stored, but it can be recovered from the file itself:
    /// almost every byte of the plaintext is zero, so for each of the 512 positions the
    /// most frequent cipher byte *is* the keystream byte. The header magic is then used
    /// as a self check - see <see cref="Load"/>.
    /// </summary>
    internal sealed class SaveFile
    {
        public const int DefaultPeriod = 512;
        public const string Magic = "MB:TL-SaveData";
        public const int HeaderVersionOffset = 0x10;
        public const int HeaderMarkerOffset = 0x18;
        public const int HeaderLengthOffset = 0x1C;
        public const uint HeaderMarker = 0x1234;

        private byte[] _cipher;
        private byte[] _key;
        private byte[] _plain;

        public string Path { get; private set; }
        public byte[] Cipher { get { return _cipher; } }
        public byte[] Key { get { return _key; } }
        public byte[] Plain { get { return _plain; } }
        public double Confidence { get; private set; }

        public long Version { get { return Bytes.ReadU32LE(_plain, HeaderVersionOffset); } }
        public long StoredLength { get { return Bytes.ReadU32LE(_plain, HeaderLengthOffset); } }
        public long Marker { get { return Bytes.ReadU32LE(_plain, HeaderMarkerOffset); } }

        /// <summary>Reads a save file, recovers the keystream, decrypts and validates it.</summary>
        public static SaveFile Load(string path, int period)
        {
            if (string.IsNullOrEmpty(path)) throw new UsageException("save file path is required");
            if (!File.Exists(path)) throw new FileNotFoundException("save file not found: " + path);
            if (period < 16 || period > 4096)
                throw new UsageException("--period must be between 16 and 4096");

            byte[] cipher = File.ReadAllBytes(path);
            if (cipher.Length < period * 16)
                throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                    "file is too small to recover the keystream ({0} bytes)", cipher.Length));

            double confidence;
            byte[] key = DeriveKey(cipher, period, out confidence);

            SaveFile save = new SaveFile();
            save.Path = path;
            save._cipher = cipher;
            save._key = key;
            save._plain = Xor(cipher, key);
            save.Confidence = confidence;
            save.ValidateHeader();
            return save;
        }

        public void ValidateHeader()
        {
            string magic = Encoding.ASCII.GetString(_plain, 0, Magic.Length);
            if (!string.Equals(magic, Magic, StringComparison.Ordinal))
                throw new InvalidDataException(
                    "decryption check failed - header is \"" + Bytes.Printable(_plain, 0, 16) +
                    "\" instead of \"" + Magic + "\".\n" +
                    "The save is not an MBTL save, or it is from an unsupported game version, or it is corrupt.");
        }

        /// <summary>
        /// Recovers the repeating keystream: per position, take the most frequent cipher byte.
        /// Confidence is the average share of the winning byte (1.0 = perfect).
        /// </summary>
        public static byte[] DeriveKey(byte[] cipher, int period, out double confidence)
        {
            int blocks = cipher.Length / period;
            byte[] key = new byte[period];
            int[] histogram = new int[256];
            double total = 0;

            for (int position = 0; position < period; position++)
            {
                Array.Clear(histogram, 0, histogram.Length);
                for (int block = 0; block < blocks; block++) histogram[cipher[block * period + position]]++;

                int bestValue = 0, bestCount = -1;
                for (int value = 0; value < 256; value++)
                {
                    if (histogram[value] > bestCount) { bestCount = histogram[value]; bestValue = value; }
                }
                key[position] = (byte)bestValue;
                total += (double)bestCount / blocks;
            }

            confidence = total / period;
            return key;
        }

        public static byte[] Xor(byte[] source, byte[] key)
        {
            byte[] result = new byte[source.Length];
            int keyLength = key.Length;
            for (int i = 0; i < source.Length; i++) result[i] = (byte)(source[i] ^ key[i % keyLength]);
            return result;
        }

        /// <summary>Encrypts the (possibly edited) plaintext back to cipher text and writes it.</summary>
        public void WriteCipher(string path)
        {
            WriteAtomic(path, Xor(_plain, _key));
        }

        /// <summary>Writes via a temp file in the same folder, then swaps it in.</summary>
        public static void WriteAtomic(string path, byte[] data)
        {
            string temp = path + ".mbtlsave.tmp";
            File.WriteAllBytes(temp, data);
            try
            {
                File.Replace(temp, path, null);
            }
            catch (Exception)
            {
                File.Copy(temp, path, true);
                try { File.Delete(temp); } catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}

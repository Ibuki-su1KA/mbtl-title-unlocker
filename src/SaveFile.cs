using System;
using System.Collections.Generic;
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

        /// <summary>Lowest per position confidence; a single bad position means a bad keystream byte.</summary>
        public double MinConfidence { get; private set; }

        /// <summary>Positions whose confidence is below <see cref="WeakPositionThreshold"/>, lowest first.</summary>
        public int[] WeakPositions { get; private set; }

        public const double WeakPositionThreshold = 0.80;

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

            double confidence, minConfidence;
            List<int> weak;
            byte[] key = DeriveKey(cipher, period, out confidence, out minConfidence, out weak);

            SaveFile save = new SaveFile();
            save.Path = path;
            save._cipher = cipher;
            save._key = key;
            save._plain = Xor(cipher, key);
            save.Confidence = confidence;
            save.MinConfidence = minConfidence;
            save.WeakPositions = weak.ToArray();
            save.ValidateHeader();
            return save;
        }

        /// <summary>
        /// Checks the decrypted header. The magic alone is only 14 bytes, so the other three
        /// fields are validated too: a keystream that is wrong anywhere usually breaks at
        /// least one of them, and a structurally impossible header means the file is not
        /// what we think it is.
        /// </summary>
        public void ValidateHeader()
        {
            string magic = Encoding.ASCII.GetString(_plain, 0, Magic.Length);
            if (!string.Equals(magic, Magic, StringComparison.Ordinal))
                throw new InvalidDataException(
                    "decryption check failed - header is \"" + Bytes.Printable(_plain, 0, 16) +
                    "\" instead of \"" + Magic + "\".\n" +
                    "The save is not an MBTL save, or it is from an unsupported game version, or it is corrupt.");

            long version = Version;
            if (version < 1 || version > 100)
                throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                    "decryption check failed - version field is {0}, which is not a plausible save version " +
                    "(1..100). The keystream is probably wrong.", version));

            if (Marker != HeaderMarker)
                throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                    "decryption check failed - marker is 0x{0:X8}, expected 0x{1:X4}. " +
                    "The keystream is probably wrong.", Marker, HeaderMarker));

            if (StoredLength != _plain.Length)
                throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                    "decryption check failed - the header says the save is {0:N0} bytes but the file is {1:N0} bytes. " +
                    "The keystream is probably wrong, or the file was truncated.", StoredLength, _plain.Length));
        }

        /// <summary>
        /// Recovers the repeating keystream: per position, take the most frequent cipher byte.
        /// Confidence is the share of the winning byte (1.0 = perfect). A low value at a single
        /// position means the keystream byte there may be wrong, which is why the minimum is
        /// reported separately from the mean.
        /// </summary>
        public static byte[] DeriveKey(byte[] cipher, int period, out double confidence)
        {
            double minConfidence;
            List<int> weak;
            return DeriveKey(cipher, period, out confidence, out minConfidence, out weak);
        }

        public static byte[] DeriveKey(byte[] cipher, int period, out double confidence,
                                       out double minConfidence, out List<int> weakPositions)
        {
            int blocks = cipher.Length / period;
            byte[] key = new byte[period];
            int[] histogram = new int[256];
            double total = 0;
            minConfidence = 1.0;
            weakPositions = new List<int>();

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

                double share = (double)bestCount / blocks;
                total += share;
                if (share < minConfidence) minConfidence = share;
                if (share < WeakPositionThreshold) weakPositions.Add(position);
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

        /// <summary>
        /// Writes via a temp file in the same folder, then swaps it in. The writable attribute
        /// is handled explicitly (a read only save is made writable for the swap and restored
        /// afterwards) and a leftover temp file is always cleaned up.
        /// </summary>
        public static void WriteAtomic(string path, byte[] data)
        {
            // Unique per call: a fixed name let two processes write into the same temp file.
            string temp = path + ".mbtlsave." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            File.WriteAllBytes(temp, data);

            bool targetWasReadOnly = false;
            try
            {
                if (File.Exists(path))
                {
                    FileAttributes attributes = File.GetAttributes(path);
                    targetWasReadOnly = (attributes & FileAttributes.ReadOnly) != 0;
                    if (targetWasReadOnly) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                }

                try
                {
                    File.Replace(temp, path, null);
                }
                catch (Exception)
                {
                    File.Copy(temp, path, true);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                if (targetWasReadOnly && File.Exists(path))
                {
                    try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly); }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}

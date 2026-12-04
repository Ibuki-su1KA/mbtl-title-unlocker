using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MbtlTitleUnlocker
{
    /// <summary>
    /// Offline self test: builds a synthetic save with a known keystream, runs the real
    /// unlock pipeline on it and checks the result. No game and no real save required,
    /// which is what CI runs.
    /// </summary>
    internal static class SelfTest
    {
        private static int _failures;
        private static int _checks;

        public static int Run(CommandLine cl)
        {
            bool keep = cl.GetBool("keep", false);
            string workDirectory = Path.Combine(Path.GetTempPath(), "mbtlsave-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(workDirectory);

            Console.WriteLine("selftest    : " + workDirectory);

            try
            {
                TestNumberParsing();
                TestByteOrder();
                TestKeystreamRecovery(workDirectory);
                TestUnlockPipeline(workDirectory);
                TestShippedTable();
            }
            catch (Exception ex)
            {
                _checks++;
                Console.Error.WriteLine("FAIL  unhandled: " + ex);
                _failures++;
            }
            finally
            {
                if (!keep)
                {
                    try { Directory.Delete(workDirectory, true); } catch (IOException) { }
                }
                else
                {
                    Console.WriteLine("kept        : " + workDirectory);
                }
            }

            Console.WriteLine();
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "selftest    : {0} checks, {1} failed", _checks, _failures));
            return _failures == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------ small checks
        private static void TestNumberParsing()
        {
            Check("parse decimal", Bytes.ParseNumber("200") == 200);
            Check("parse hex", Bytes.ParseNumber("0xE7") == 231);
            Check("parse hex upper", Bytes.ParseNumber("0XE7") == 231);
        }

        private static void TestByteOrder()
        {
            byte[] buffer = new byte[8];
            Bytes.WriteU16BE(buffer, 0, 0x1234);
            Check("u16 big endian bytes", buffer[0] == 0x12 && buffer[1] == 0x34);
            Check("u16 big endian round trip", Bytes.ReadU16BE(buffer, 0) == 0x1234);

            Bytes.WriteLE(buffer, 2, 0x12345678, 4);
            Check("u32 little endian bytes", buffer[2] == 0x78 && buffer[5] == 0x12);
            Check("u32 little endian round trip", Bytes.ReadU32LE(buffer, 2) == 0x12345678);
        }

        // ------------------------------------------------------------ fixture
        private const int SyntheticPages = AchievementTable.RecordsStartPage +
                                          AchievementTable.PagesPerCharacter * (AchievementTable.MaxCharacter + 1) + 8;

        private static byte[] BuildSyntheticPlaintext()
        {
            byte[] plain = new byte[SyntheticPages * AchievementTable.PageSize];

            byte[] magic = System.Text.Encoding.ASCII.GetBytes(SaveFile.Magic + " ");
            Array.Copy(magic, 0, plain, 0, magic.Length);
            Bytes.WriteU32LE(plain, SaveFile.HeaderVersionOffset, 13);
            Bytes.WriteU32LE(plain, SaveFile.HeaderMarkerOffset, SaveFile.HeaderMarker);
            Bytes.WriteU32LE(plain, SaveFile.HeaderLengthOffset, plain.Length);

            // A couple of pre existing counters, including one that must not be lowered.
            Bytes.WriteU16BE(plain, AchievementTable.SlotOffset(0, 1), 38);
            Bytes.WriteU16BE(plain, AchievementTable.SlotOffset(3, 40), 200);
            Bytes.WriteU16BE(plain, AchievementTable.SlotOffset(7, 41), 5);
            return plain;
        }

        private static byte[] BuildSyntheticKey()
        {
            // Deterministic pseudo random keystream, so failures are reproducible.
            byte[] key = new byte[SaveFile.DefaultPeriod];
            uint state = 0x5EED1234;
            for (int i = 0; i < key.Length; i++)
            {
                state = state * 1664525 + 1013904223;
                key[i] = (byte)(state >> 24);
            }
            return key;
        }

        private static void TestKeystreamRecovery(string workDirectory)
        {
            byte[] plain = BuildSyntheticPlaintext();
            byte[] key = BuildSyntheticKey();
            string path = Path.Combine(workDirectory, "_savedata1.dat");
            File.WriteAllBytes(path, SaveFile.Xor(plain, key));

            SaveFile loaded = SaveFile.Load(path, SaveFile.DefaultPeriod);
            bool keyMatches = true;
            for (int i = 0; i < key.Length; i++)
            {
                if (loaded.Key[i] != key[i]) { keyMatches = false; break; }
            }

            Check("keystream recovered exactly", keyMatches);
            Check("keystream confidence > 0.99", loaded.Confidence > 0.99);
            Check("header validated", loaded.Version == 13 && loaded.StoredLength == plain.Length);
            Check("plaintext round trip", SameBytes(loaded.Plain, plain));
        }

        private static void TestUnlockPipeline(string workDirectory)
        {
            byte[] key = BuildSyntheticKey();
            string path = Path.Combine(workDirectory, "_savedata1.dat");
            int originalSize = (int)new FileInfo(path).Length;

            List<SlotEntry> table = new List<SlotEntry>();
            table.Add(new SlotEntry(0, 1, 50));     // below current value 38 -> raise
            table.Add(new SlotEntry(0, 2, 75));
            table.Add(new SlotEntry(3, 40, 7));     // current 200 -> must stay 200
            table.Add(new SlotEntry(5, 40, 7));
            table.Add(new SlotEntry(22, 1023, 12)); // last slot of the last character record

            SaveFile save = SaveFile.Load(path, SaveFile.DefaultPeriod);
            UnlockPlan plan = UnlockPlan.Build(save, table, 255, AchievementTable.ComRatingDefaultValue);
            Check("plan only raises counters", plan.Changes.Count > 0 && plan.AlreadySatisfied == 1);

            string backup = Backup.Create(path, Path.Combine(workDirectory, "backups"), "bak");
            Check("backup created", File.Exists(backup) && new FileInfo(backup).Length == originalSize);

            plan.Apply(save);
            save.WriteCipher(path);

            Check("file size unchanged", new FileInfo(path).Length == originalSize);

            SaveFile verify = SaveFile.Load(path, SaveFile.DefaultPeriod);
            Check("every counter verified", plan.Verify(verify).Count == 0);
            Check("slot 1 raised to 50", Bytes.ReadU16BE(verify.Plain, AchievementTable.SlotOffset(0, 1)) == 50);
            Check("slot 2 raised to 75", Bytes.ReadU16BE(verify.Plain, AchievementTable.SlotOffset(0, 2)) == 75);
            Check("existing high value kept", Bytes.ReadU16BE(verify.Plain, AchievementTable.SlotOffset(3, 40)) == 200);
            Check("untouched counter intact", Bytes.ReadU16BE(verify.Plain, AchievementTable.SlotOffset(7, 41)) == 5);
            Check("last slot of last character written",
                Bytes.ReadU16BE(verify.Plain, AchievementTable.SlotOffset(22, 1023)) == 12);
            Check("com rating slot written",
                Bytes.ReadU16BE(verify.Plain, AchievementTable.SlotOffset(0, AchievementTable.ComRatingFirstSlot)) == AchievementTable.ComRatingDefaultValue);
            Check("raw bytes are big endian",
                verify.Plain[AchievementTable.SlotOffset(5, 40)] == 0 && verify.Plain[AchievementTable.SlotOffset(5, 40) + 1] == 7);
            Check("header still valid", verify.Version == 13);

            UnlockPlan second = UnlockPlan.Build(verify, table, 255, AchievementTable.ComRatingDefaultValue);
            Check("second run is a no-op", !second.HasChanges);

            List<string> backups = Backup.List(path, Path.Combine(workDirectory, "backups"));
            Check("backup is listed", backups.Count == 1);
            Check("latest backup resolves", Backup.Latest(path, Path.Combine(workDirectory, "backups"), false) == backup);

            // Restore path: copy the backup back and confirm the original value returns.
            File.Copy(backup, path, true);
            SaveFile restored = SaveFile.Load(path, SaveFile.DefaultPeriod);
            Check("restore returns original value", Bytes.ReadU16BE(restored.Plain, AchievementTable.SlotOffset(0, 1)) == 38);

            // Restore takes a "before_restore" safety copy first. That copy holds the state
            // that was just thrown away, so an automatic restore must never pick it up -
            // otherwise running restore twice would undo the first restore.
            string safety = Backup.Create(path, Path.Combine(workDirectory, "backups"), "before_restore");
            Check("safety copy is recognised", Backup.IsSafetyCopy(safety));
            Check("normal backup is not a safety copy", !Backup.IsSafetyCopy(backup));
            Check("automatic restore skips safety copies",
                Backup.Latest(path, Path.Combine(workDirectory, "backups"), false) == backup);
        }

        private static void TestShippedTable()
        {
            string tablePath = null;
            try { tablePath = Commands.ResolveTablePath(null); }
            catch (FileNotFoundException) { }

            if (tablePath == null)
            {
                Console.WriteLine("SKIP  shipped achievement table (data/achievement-slots.csv not found from here)");
                return;
            }

            List<SlotEntry> entries = AchievementTable.Load(tablePath);
            Check("shipped table loaded (" + entries.Count + " counters)", entries.Count > 500);
            Check("shipped table addresses stay inside a real save",
                AchievementTable.SlotOffset(AchievementTable.MaxCharacter, AchievementTable.MaxSlot) < 595543);
        }

        // ------------------------------------------------------------ helpers
        private static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static void Check(string name, bool condition)
        {
            _checks++;
            if (condition)
            {
                Console.WriteLine("PASS  " + name);
            }
            else
            {
                _failures++;
                Console.Error.WriteLine("FAIL  " + name);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
            cl.AssertKnownOptions("keep");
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
                TestRecordBounds(workDirectory);
                TestBackupCollision(workDirectory);
                TestVerifyIsStrict(workDirectory);
                TestCsvQuoting(workDirectory);
                TestPatchRejectsTooWideValue(workDirectory);
                TestPatchAcceptsFullWidthValue(workDirectory);
                TestPatchRefusesWeakKeystream(workDirectory);
                TestRestoreValidatesBackupFirst(workDirectory);
                TestRestoreHandlesReadOnlySave(workDirectory);
                TestBackupLatestPrefersSameSecondEdition(workDirectory);
                TestMixedOutOfRangeTableIsNotAnError(workDirectory);
                TestDiffNoticesLengthDifference(workDirectory);
                TestDiffDoesNotWrapAtDifferentLengths(workDirectory);
                TestWeakKeystreamIsDetected(workDirectory);
                TestDryRunIsConsistentUnderWeakKeystream(workDirectory);
                TestNoOpRunSkipsWeakKeystreamGate(workDirectory);
                TestThresholdToleratesRealSaveNoise(workDirectory);
                TestRestoreSelfIsNoOp(workDirectory);
                TestSaveLockIsExclusive(workDirectory);
                TestGameCheckFailsClosed();
                TestEveryCommandHonoursDryRun(workDirectory);
                TestUnknownOptionsAreRejected(workDirectory);
                TestBackupFolderErrorIsActionable(workDirectory);
                TestDryRunPredictsTruncatedFile(workDirectory);
                TestBackupListFindsAliasedPath(workDirectory);
                TestCsvEncodings(workDirectory);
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

        /// <summary>Blocks per synthetic save, i.e. the number of 512 byte pages.</summary>
        private const int SavePageCount = SyntheticPages;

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
            table.Add(new SlotEntry(22, AchievementTable.MaxSlotInRecord, 12)); // last addressable slot of the last record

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
            Check("last addressable slot of the last character written",
                Bytes.ReadU16BE(verify.Plain, AchievementTable.SlotOffset(22, AchievementTable.MaxSlotInRecord)) == 12);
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

            int highest = 0;
            foreach (SlotEntry entry in entries) if (entry.Slot > highest) highest = entry.Slot;
            Check("shipped table slots fit inside one character record (" + highest + " <= " + AchievementTable.MaxSlotInRecord + ")",
                highest <= AchievementTable.MaxSlotInRecord);
        }

        // ------------------------------------------------------------ regression tests

        /// <summary>A fresh synthetic save file on disk; returns its path.</summary>
        private static string NewSyntheticSave(string directory, string name)
        {
            string path = Path.Combine(directory, name);
            File.WriteAllBytes(path, SaveFile.Xor(BuildSyntheticPlaintext(), BuildSyntheticKey()));
            return path;
        }

        /// <summary>Runs a command while capturing its console output.</summary>
        private static int Capture(Func<int> command, out string output)
        {
            TextWriter previousOut = Console.Out;
            TextWriter previousError = Console.Error;
            StringWriter writer = new StringWriter();
            try
            {
                Console.SetOut(writer);
                Console.SetError(writer);
                return command();
            }
            finally
            {
                Console.SetOut(previousOut);
                Console.SetError(previousError);
                output = writer.ToString();
            }
        }

        /// <summary>Slots past the end of a 2048 byte record must be refused, not written into the next character.</summary>
        private static void TestRecordBounds(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "bounds");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");

            Check("slot 900 lies outside the record of character 0",
                AchievementTable.SlotOffset(0, 900) + 2 > AchievementTable.RecordEnd(0));

            List<SlotEntry> table = new List<SlotEntry>();
            table.Add(new SlotEntry(0, 900, 77));
            table.Add(new SlotEntry(0, AchievementTable.MaxSlotInRecord, 5));

            SaveFile save = SaveFile.Load(path, SaveFile.DefaultPeriod);
            UnlockPlan plan = UnlockPlan.Build(save, table, 255, 0);

            Check("over-long slot is reported out of range", plan.OutOfRange == 1);
            Check("last addressable slot is written", plan.Changes.Count == 1);
            Check("no change lands in character 1's record",
                plan.Changes[0].Offset < AchievementTable.RecordStart(1));
        }

        /// <summary>Two backups inside the same second must both survive.</summary>
        private static void TestBackupCollision(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "collision");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            string backupDirectory = Path.Combine(directory, "backs");

            string first = Backup.Create(path, backupDirectory, "bak");
            string second = Backup.Create(path, backupDirectory, "bak");

            Check("same-second backups get distinct names", first != second);
            Check("both same-second backups exist", File.Exists(first) && File.Exists(second));
            Check("same-second backups are both listed", Backup.List(path, backupDirectory).Count == 2);
            Check("backup timestamp still parses",
                Backup.TimestampOf(second) > new DateTime(2020, 1, 1));
        }

        /// <summary>Verification must notice a counter that ended up too high, not just too low.</summary>
        private static void TestVerifyIsStrict(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "strict");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");

            List<SlotEntry> table = new List<SlotEntry>();
            table.Add(new SlotEntry(0, 1, 50));

            SaveFile save = SaveFile.Load(path, SaveFile.DefaultPeriod);
            UnlockPlan plan = UnlockPlan.Build(save, table, 255, 0);
            plan.Apply(save);
            save.WriteCipher(path);

            SaveFile good = SaveFile.Load(path, SaveFile.DefaultPeriod);
            Check("exact target verifies", plan.Verify(good).Count == 0);

            Bytes.WriteU16BE(good.Plain, AchievementTable.SlotOffset(0, 1), 51);
            Check("value one above target fails verification", plan.Verify(good).Count == 1);
        }

        /// <summary>A quoted field that contains a comma must not be split into numbers.</summary>
        private static void TestCsvQuoting(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "csv");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "table.csv");
            File.WriteAllText(path,
                "# comment\r\ncharacter,slot,count\r\n\"0,1\",2,55\r\n4,5,6\r\n\"7\",\"8\",\"9\"\r\n");

            List<SlotEntry> entries = AchievementTable.Load(path);
            Check("quoted comma field is skipped, not split", entries.Count == 2);
            Check("plain row after the quoted one still loads",
                entries[0].Character == 4 && entries[0].Slot == 5 && entries[0].Count == 6);
            Check("quoted numbers are accepted", entries[1].Character == 7 && entries[1].Count == 9);
        }

        /// <summary>A value that does not fit the chosen width must be refused before any write.</summary>
        private static void TestPatchRejectsTooWideValue(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "patch");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            byte[] before = File.ReadAllBytes(path);

            bool rejected = false;
            string output;
            int code = Capture(delegate
            {
                try
                {
                    return Commands.Patch(CommandLine.Parse(new string[]
                    { path, "0x100", "300", "--bytes", "1", "--force" }));
                }
                catch (UsageException)
                {
                    rejected = true;
                    return 2;
                }
            }, out output);

            Check("too wide value is rejected as a usage error", rejected && code == 2);
            Check("rejected patch does not touch the file", SameBytes(before, File.ReadAllBytes(path)));
        }

        /// <summary>A truncated backup must be rejected before it overwrites a good save.</summary>
        private static void TestRestoreValidatesBackupFirst(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "restore");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");

            byte[] good = File.ReadAllBytes(path);
            string truncated = Path.Combine(directory, "truncated.bak");
            byte[] half = new byte[good.Length / 3];
            Array.Copy(good, half, half.Length);
            File.WriteAllBytes(truncated, half);

            bool refused = false;
            string output;
            Capture(delegate
            {
                try
                {
                    return Commands.Restore(CommandLine.Parse(new string[]
                    { path, "--file", truncated, "--dir", Path.Combine(directory, "backs"), "--force" }));
                }
                catch (InvalidDataException)
                {
                    refused = true;
                    return 1;
                }
            }, out output);

            Check("truncated backup is refused", refused);
            Check("refused restore leaves the save untouched", SameBytes(good, File.ReadAllBytes(path)));
        }

        /// <summary>diff must not report "0 differences" when the files differ in length.</summary>
        private static void TestDiffNoticesLengthDifference(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "diff");
            Directory.CreateDirectory(directory);

            string shorter = NewSyntheticSave(directory, "a.dat");
            byte[] longer = File.ReadAllBytes(shorter);
            byte[] extended = new byte[longer.Length + AchievementTable.PageSize];
            Array.Copy(longer, extended, longer.Length);

            // keep the header consistent so the longer file still loads
            byte[] plain = SaveFile.Xor(extended, BuildSyntheticKey());
            Bytes.WriteU32LE(plain, SaveFile.HeaderLengthOffset, extended.Length);
            File.WriteAllBytes(Path.Combine(directory, "b.dat"), SaveFile.Xor(plain, BuildSyntheticKey()));

            string output;
            int code = Capture(delegate
            {
                return Commands.Diff(CommandLine.Parse(new string[]
                { shorter, Path.Combine(directory, "b.dat") }));
            }, out output);

            Check("diff succeeds on different lengths", code == 0);
            Check("diff reports the length difference", output.IndexOf("differ in size", StringComparison.Ordinal) >= 0);
            Check("diff does not claim zero differences", output.IndexOf("differences : 0 bytes", StringComparison.Ordinal) < 0);
        }

        /// <summary>A keystream position that is not clearly dominant must be reported, and unlock must refuse it.</summary>
        private static void TestWeakKeystreamIsDetected(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "weak");
            Directory.CreateDirectory(directory);

            byte[] cipher = SaveFile.Xor(BuildSyntheticPlaintext(), BuildSyntheticKey());
            const int weakPosition = 265;
            int blocks = cipher.Length / SaveFile.DefaultPeriod;
            for (int block = 0; block < blocks; block++)
                cipher[block * SaveFile.DefaultPeriod + weakPosition] = (byte)(block % 256);
            string path = Path.Combine(directory, "_savedata1.dat");
            File.WriteAllBytes(path, cipher);

            SaveFile save = SaveFile.Load(path, SaveFile.DefaultPeriod);
            bool reported = false;
            foreach (int position in save.WeakPositions) if (position == weakPosition) reported = true;

            Check("weak keystream position is reported", reported);
            Check("minimum confidence drops below the threshold", save.MinConfidence < SaveFile.WeakPositionThreshold);

            string output;
            int code = 0;
            try
            {
                code = Capture(delegate
                {
                    return Commands.Unlock(CommandLine.Parse(new string[]
                    { path, "--table", WriteSmallTable(directory), "--backup-dir", Path.Combine(directory, "backs") }));
                }, out output);
            }
            catch (InvalidOperationException ex)
            {
                // thrown when MBTL.exe happens to be running on the developer machine
                Check("weak keystream check skipped (game running)", ex.Message.IndexOf("MBTL.exe", StringComparison.Ordinal) >= 0);
                return;
            }

            Check("unlock refuses a weak keystream", code == 1);
            Check("refusal mentions the confidence", output.IndexOf("confidence", StringComparison.OrdinalIgnoreCase) >= 0);
            Check("refusal writes nothing", !Directory.Exists(Path.Combine(directory, "backs")));
        }

        private static string WriteSmallTable(string directory)
        {
            string path = Path.Combine(directory, "small-table.csv");
            File.WriteAllText(path, "character,slot,count\r\n0,1,50\r\n");
            return path;
        }

        /// <summary>
        /// Synthetic save where one keystream position is not clearly dominant. The position is
        /// 400 - inside a page but outside the slot the tests then use, so "the weak byte" and
        /// "the counter under test" cannot mask each other.
        /// </summary>
        private static string NewWeakSave(string directory, string name, int dominant, int other)
        {
            byte[] cipher = SaveFile.Xor(BuildSyntheticPlaintext(), BuildSyntheticKey());
            const int weakPosition = 400;
            int blocks = cipher.Length / SaveFile.DefaultPeriod;
            for (int block = 0; block < blocks; block++)
                cipher[block * SaveFile.DefaultPeriod + weakPosition] = (byte)(block < dominant ? 0x42 : 0x01);

            string path = Path.Combine(directory, name);
            File.WriteAllBytes(path, cipher);
            return path;
        }

        /// <summary>Both previews must agree: exit 0, and both say a real run would refuse.</summary>
        private static void TestDryRunIsConsistentUnderWeakKeystream(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "dryrun");
            Directory.CreateDirectory(directory);
            string path = NewWeakSave(directory, "_savedata1.dat", SavePageCount / 2, SavePageCount / 2);

            string unlockOutput, patchOutput;
            int unlockCode, patchCode;
            try
            {
                unlockCode = Capture(delegate
                {
                    return Commands.Unlock(CommandLine.Parse(new string[]
                    { path, "--table", WriteSmallTable(directory), "--no-com", "--dry-run" }));
                }, out unlockOutput);

                patchCode = Capture(delegate
                {
                    return Commands.Patch(CommandLine.Parse(new string[]
                    { path, "0x5908", "100", "--bytes", "2", "--be", "--dry-run" }));
                }, out patchOutput);
            }
            catch (InvalidOperationException ex)
            {
                Check("dry run consistency check skipped (game running)", ex.Message.IndexOf("MBTL.exe", StringComparison.Ordinal) >= 0);
                return;
            }

            Check("unlock --dry-run exits 0 on a weak keystream", unlockCode == 0);
            Check("patch --dry-run exits 0 on a weak keystream", patchCode == 0);
            Check("both previews say a real run would refuse",
                unlockOutput.IndexOf("a real run would refuse", StringComparison.Ordinal) >= 0 &&
                patchOutput.IndexOf("a real run would refuse", StringComparison.Ordinal) >= 0);
            Check("previews create no backup", !Directory.Exists(Path.Combine(directory, "backs")));
        }

        /// <summary>A run with nothing to write must not be blocked by the keystream gate.</summary>
        private static void TestNoOpRunSkipsWeakKeystreamGate(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "noop");
            Directory.CreateDirectory(directory);

            // counters already at target, but one keystream position looks shaky
            byte[] plain = BuildSyntheticPlaintext();
            Bytes.WriteU16BE(plain, AchievementTable.SlotOffset(0, 1), 50);
            byte[] cipher = SaveFile.Xor(plain, BuildSyntheticKey());
            int blocks = cipher.Length / SaveFile.DefaultPeriod;
            // position 400 (page offset 0x190, slot 69) overlaps nothing in the small table
            for (int block = 0; block < blocks; block++)
                cipher[block * SaveFile.DefaultPeriod + 400] = (byte)(block % 256);
            string path = Path.Combine(directory, "_savedata1.dat");
            File.WriteAllBytes(path, cipher);

            SaveFile save = SaveFile.Load(path, SaveFile.DefaultPeriod);
            Check("no-op fixture really has a weak position", save.WeakPositions.Length > 0);

            string output;
            int code;
            try
            {
                code = Capture(delegate
                {
                    return Commands.Unlock(CommandLine.Parse(new string[]
                    { path, "--table", WriteSmallTable(directory), "--no-com", "--backup-dir", Path.Combine(directory, "backs") }));
                }, out output);
            }
            catch (InvalidOperationException ex)
            {
                Check("no-op gate check skipped (game running)", ex.Message.IndexOf("MBTL.exe", StringComparison.Ordinal) >= 0);
                return;
            }

            Check("a no-op run is not blocked by the gate", code == 0);
            Check("a no-op run reports nothing to do", output.IndexOf("nothing to do", StringComparison.Ordinal) >= 0);
        }

        /// <summary>The threshold must sit below what real saves achieve (0.906 / 0.922).</summary>
        private static void TestThresholdToleratesRealSaveNoise(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "threshold");
            Directory.CreateDirectory(directory);

            Check("threshold is 0.80", Math.Abs(SaveFile.WeakPositionThreshold - 0.80) < 0.0001);

            // 120 of 144 blocks dominate -> 0.8333, the value a 73,728 byte archive produced
            string path = NewWeakSave(directory, "_savedata1.dat", 120, 24);
            SaveFile save = SaveFile.Load(path, SaveFile.DefaultPeriod);
            bool positionWeak = false;
            foreach (int position in save.WeakPositions) if (position == 400) positionWeak = true;

            Check("a 0.8333 position is not treated as weak", !positionWeak);
        }

        /// <summary>Restoring a file onto itself must be a harmless no-op, not a write.</summary>
        private static void TestRestoreSelfIsNoOp(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "selfrestore");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            byte[] before = File.ReadAllBytes(path);
            string backupDirectory = Path.Combine(directory, "backs");

            string output;
            int code = Capture(delegate
            {
                return Commands.Restore(CommandLine.Parse(new string[]
                { path, "--file", path, "--dir", backupDirectory }));
            }, out output);

            Check("restoring onto itself reports nothing to do",
                code == 0 && output.IndexOf("are the same file", StringComparison.Ordinal) >= 0);
            Check("restoring onto itself changes nothing", SameBytes(before, File.ReadAllBytes(path)));
            Check("restoring onto itself creates no backup", !Directory.Exists(backupDirectory));
        }

        /// <summary>Every command that can write must treat --dry-run as "write nothing".</summary>
        private static void TestEveryCommandHonoursDryRun(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "dryall");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            byte[] before = File.ReadAllBytes(path);
            string backupDirectory = Path.Combine(directory, "backs");

            string output;
            int backupCode = Capture(delegate
            {
                return Commands.BackupNow(CommandLine.Parse(new string[] { path, "--dir", backupDirectory, "--dry-run" }));
            }, out output);
            Check("backup --dry-run exits 0", backupCode == 0);
            Check("backup --dry-run creates nothing", !Directory.Exists(backupDirectory));
            Check("backup --dry-run says what it would create",
                output.IndexOf("would create", StringComparison.Ordinal) >= 0);

            // a real backup first, so restore has something to point at
            string realBackup;
            Capture(delegate
            {
                return Commands.BackupNow(CommandLine.Parse(new string[] { path, "--dir", backupDirectory }));
            }, out output);
            realBackup = Backup.Latest(path, backupDirectory, false);
            Check("a real backup was made for the restore test", realBackup != null && File.Exists(realBackup));

            // change the save, then preview a restore
            Bytes.WriteU16BE((SaveFile.Load(path, SaveFile.DefaultPeriod)).Plain, AchievementTable.SlotOffset(0, 2), 9);
            File.WriteAllBytes(path, SaveFile.Xor(SaveFile.Load(path, SaveFile.DefaultPeriod).Plain, BuildSyntheticKey()));
            byte[] modified = File.ReadAllBytes(path);

            int restoreCode = Capture(delegate
            {
                return Commands.Restore(CommandLine.Parse(new string[] { path, "--dir", backupDirectory, "--dry-run" }));
            }, out output);
            Check("restore --dry-run exits 0", restoreCode == 0);
            Check("restore --dry-run writes nothing", SameBytes(modified, File.ReadAllBytes(path)));
            Check("restore --dry-run says what it would restore",
                output.IndexOf("would restore", StringComparison.Ordinal) >= 0);
            Check("restore --dry-run creates no safety copy",
                Backup.List(path, backupDirectory).Count == 1);
        }

        /// <summary>A flag a command does not implement must be an error, not silently ignored.</summary>
        private static void TestUnknownOptionsAreRejected(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "options");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");

            bool rejected = false;
            string output;
            int code = Capture(delegate
            {
                try
                {
                    return Commands.BackupNow(CommandLine.Parse(new string[]
                    { path, "--dir", Path.Combine(directory, "backs"), "--no-such-flag" }));
                }
                catch (UsageException)
                {
                    rejected = true;
                    return 2;
                }
            }, out output);

            Check("an unknown option is a usage error", rejected && code == 2);
            Check("an unknown option creates nothing", !Directory.Exists(Path.Combine(directory, "backs")));
        }

        /// <summary>
        /// When the backup folder cannot be created the user must get an actionable message,
        /// not a bare "access denied", and the save must stay untouched.
        /// </summary>
        private static void TestBackupFolderErrorIsActionable(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "backupfolder");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            byte[] before = File.ReadAllBytes(path);

            string impossible = Path.Combine("Z:", "no-such-drive", "mbtl-backups");
            string message = null;
            try
            {
                Backup.Create(path, impossible, "bak");
            }
            catch (IOException ex)
            {
                message = ex.Message;
            }

            Check("an unusable backup folder raises a clear error", message != null);
            Check("the error mentions --backup-dir",
                message != null && message.IndexOf("--backup-dir", StringComparison.Ordinal) >= 0);
            Check("the error says the save was not touched",
                message != null && message.IndexOf("not touched", StringComparison.Ordinal) >= 0);
            Check("the save is unchanged after the failure", SameBytes(before, File.ReadAllBytes(path)));
        }

        /// <summary>A preview of a file with no addressable counter must warn, like the real run does.</summary>
        private static void TestDryRunPredictsTruncatedFile(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "truncated");
            Directory.CreateDirectory(directory);

            byte[] plain = new byte[16 * 512];
            byte[] magic = System.Text.Encoding.ASCII.GetBytes(SaveFile.Magic + " ");
            Array.Copy(magic, 0, plain, 0, magic.Length);
            Bytes.WriteU32LE(plain, SaveFile.HeaderVersionOffset, 13);
            Bytes.WriteU32LE(plain, SaveFile.HeaderMarkerOffset, SaveFile.HeaderMarker);
            Bytes.WriteU32LE(plain, SaveFile.HeaderLengthOffset, plain.Length);
            string path = Path.Combine(directory, "_savedata1.dat");
            File.WriteAllBytes(path, SaveFile.Xor(plain, BuildSyntheticKey()));

            string output;
            int code;
            try
            {
                code = Capture(delegate
                {
                    return Commands.Unlock(CommandLine.Parse(new string[]
                    { path, "--table", WriteSmallTable(directory), "--no-com", "--dry-run" }));
                }, out output);
            }
            catch (InvalidOperationException ex)
            {
                Check("truncated-file preview check skipped (game running)", ex.Message.IndexOf("MBTL.exe", StringComparison.Ordinal) >= 0);
                return;
            }

            Check("preview of a truncated file still exits 0", code == 0);
            Check("preview predicts that a real run would refuse",
                output.IndexOf("no counter could be addressed", StringComparison.Ordinal) >= 0);
        }

        /// <summary>Backups must be found again even when the same file is named in another case.</summary>
        private static void TestBackupListFindsAliasedPath(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "alias");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            string backupDirectory = Path.Combine(directory, "backs");

            Backup.Create(path, backupDirectory, "bak");

            string alias = Path.Combine(directory, "_SAVEDATA1.DAT");
            Check("the alias really points at the same file", File.Exists(alias));
            Check("a differently cased path finds the backup",
                Backup.List(Path.Combine(directory, "_SAVEDATA1.DAT"), backupDirectory).Count == 1);
        }

        /// <summary>Excel writes CSV as UTF-16; with and without a BOM both must load.</summary>
        private static void TestCsvEncodings(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "encodings");
            Directory.CreateDirectory(directory);

            string body = "character,slot,count\r\n4,5,6\r\n";

            string withBom = Path.Combine(directory, "utf16-bom.csv");
            File.WriteAllText(withBom, body, System.Text.Encoding.Unicode);

            string withoutBom = Path.Combine(directory, "utf16-nobom.csv");
            File.WriteAllBytes(withoutBom, System.Text.Encoding.Unicode.GetBytes(body));

            string utf8 = Path.Combine(directory, "utf8.csv");
            File.WriteAllText(utf8, body, new System.Text.UTF8Encoding(true));

            List<SlotEntry> a = AchievementTable.Load(withBom);
            List<SlotEntry> b = AchievementTable.Load(withoutBom);
            List<SlotEntry> c = AchievementTable.Load(utf8);
            Check("UTF-16 with BOM loads", a.Count == 1 && a[0].Slot == 5 && a[0].Count == 6);
            Check("UTF-16 without BOM loads", b.Count == 1 && b[0].Slot == 5 && b[0].Count == 6);
            Check("UTF-8 with BOM loads", c.Count == 1 && c[0].Slot == 5 && c[0].Count == 6);
        }

        /// <summary>
        /// The "is the game running" check must fail closed: unreadable process list refuses
        /// the write instead of letting it through.
        /// </summary>
        private static void TestGameCheckFailsClosed()
        {
            Func<string, Process[]> original = Commands.ProcessLookup;
            try
            {
                Commands.ProcessLookup = delegate(string name)
                {
                    throw new UnauthorizedAccessException("blocked by security software");
                };

                string refusedMessage = null;
                try { Commands.AssertGameClosed(false); }
                catch (InvalidOperationException ex) { refusedMessage = ex.Message; }
                Check("an unreadable process list is refused", refusedMessage != null);
                Check("the refusal mentions --force",
                    refusedMessage != null && refusedMessage.IndexOf("--force", StringComparison.Ordinal) >= 0);

                bool forcedAllowed = true;
                try { Commands.AssertGameClosed(true); } catch (Exception) { forcedAllowed = false; }
                Check("--force overrides an unreadable process list", forcedAllowed);

                Commands.ProcessLookup = delegate(string name) { return new Process[] { Process.GetCurrentProcess() }; };
                string runningMessage = null;
                try { Commands.AssertGameClosed(false); }
                catch (InvalidOperationException ex) { runningMessage = ex.Message; }
                Check("a running game is refused",
                    runningMessage != null && runningMessage.IndexOf("is running", StringComparison.Ordinal) >= 0);

                Commands.ProcessLookup = delegate(string name) { return new Process[0]; };
                bool allowedWhenClosed = true;
                try { Commands.AssertGameClosed(false); } catch (Exception) { allowedWhenClosed = false; }
                Check("no running game is allowed", allowedWhenClosed);
            }
            finally
            {
                Commands.ProcessLookup = original;
            }
        }

        /// <summary>Two instances must not edit one save at the same time.</summary>
        private static void TestSaveLockIsExclusive(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "lock");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");

            Exception secondAttempt = null;
            using (SaveLock.Acquire(path))
            {
                System.Threading.Thread worker = new System.Threading.Thread(delegate()
                {
                    try
                    {
                        using (SaveLock.Acquire(path, TimeSpan.FromMilliseconds(200))) { }
                    }
                    catch (Exception ex) { secondAttempt = ex; }
                });
                worker.IsBackground = true;
                worker.Start();
                worker.Join(5000);
            }

            Check("a second instance is refused while the lock is held",
                secondAttempt is InvalidOperationException);
            Check("the refusal mentions the other instance",
                secondAttempt != null && secondAttempt.Message.IndexOf("another MBTLSave instance", StringComparison.Ordinal) >= 0);

            bool reacquired = false;
            using (SaveLock.Acquire(path, TimeSpan.FromMilliseconds(500))) { reacquired = true; }
            Check("the lock is released again", reacquired);
        }

        /// <summary>An 8 byte field must accept the full unsigned range, hex or decimal.</summary>
        private static void TestPatchAcceptsFullWidthValue(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "wide");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");

            string output;
            int code = Capture(delegate
            {
                return Commands.Patch(CommandLine.Parse(new string[]
                { path, "0x100", "0xFFFFFFFFFFFFFFFF", "--bytes", "8", "--force", "--no-backup" }));
            }, out output);

            Check("patch accepts 0xFFFFFFFFFFFFFFFF in 8 bytes", code == 0);

            // The file on disk is encrypted, so check the value through a decrypt.
            SaveFile save = SaveFile.Load(path, SaveFile.DefaultPeriod);
            Check("8 byte unsigned value is written", Bytes.ReadLEUnsigned(save.Plain, 0x100, 8) == ulong.MaxValue);

            int decimalCode = Capture(delegate
            {
                return Commands.Patch(CommandLine.Parse(new string[]
                { path, "0x108", "18446744073709551615", "--bytes", "8", "--force", "--no-backup" }));
            }, out output);
            Check("patch accepts the decimal form of 2^64-1", decimalCode == 0);
        }

        /// <summary>patch writes too, so the weak keystream gate must apply to it as well.</summary>
        private static void TestPatchRefusesWeakKeystream(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "weakpatch");
            Directory.CreateDirectory(directory);

            byte[] cipher = SaveFile.Xor(BuildSyntheticPlaintext(), BuildSyntheticKey());
            const int weakPosition = 265;
            int blocks = cipher.Length / SaveFile.DefaultPeriod;
            for (int block = 0; block < blocks; block++)
                cipher[block * SaveFile.DefaultPeriod + weakPosition] = (byte)(block % 256);
            string path = Path.Combine(directory, "_savedata1.dat");
            File.WriteAllBytes(path, cipher);
            byte[] before = File.ReadAllBytes(path);

            string output;
            int code;
            try
            {
                code = Capture(delegate
                {
                    return Commands.Patch(CommandLine.Parse(new string[]
                    { path, "0x5908", "100", "--bytes", "2", "--be", "--no-backup" }));
                }, out output);
            }
            catch (InvalidOperationException ex)
            {
                Check("weak keystream patch check skipped (game running)", ex.Message.IndexOf("MBTL.exe", StringComparison.Ordinal) >= 0);
                return;
            }

            Check("patch refuses a weak keystream", code == 1);
            Check("refused patch writes nothing", SameBytes(before, File.ReadAllBytes(path)));

            int forced = Capture(delegate
            {
                return Commands.Patch(CommandLine.Parse(new string[]
                { path, "0x5908", "100", "--bytes", "2", "--be", "--no-backup", "--force" }));
            }, out output);
            Check("--force bypasses the weak keystream gate",
                output.IndexOf("keystream position(s) are below", StringComparison.Ordinal) < 0);
            // Offset 0x5908 is 0x108 into a page, so its high byte sits on the weak position:
            // with a wrong key byte there the fresh read back detects it and refuses to claim success.
            Check("forced patch on a bad key still fails its own verification",
                forced == 1 && output.IndexOf("did not stick", StringComparison.Ordinal) >= 0);
        }

        /// <summary>restore must cope with a read-only save, like unlock does.</summary>
        private static void TestRestoreHandlesReadOnlySave(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "readonly");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);

            string output;
            try
            {
                int unlockCode = Capture(delegate
                {
                    return Commands.Unlock(CommandLine.Parse(new string[]
                    { path, "--table", WriteSmallTable(directory), "--no-com", "--backup-dir", Path.Combine(directory, "backs") }));
                }, out output);
                Check("unlock works on a read-only save", unlockCode == 0);
                Check("read-only attribute survives unlock",
                    (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0);

                int restoreCode = Capture(delegate
                {
                    return Commands.Restore(CommandLine.Parse(new string[]
                    { path, "--dir", Path.Combine(directory, "backs") }));
                }, out output);
                Check("restore works on a read-only save", restoreCode == 0);

                SaveFile restored = SaveFile.Load(path, SaveFile.DefaultPeriod);
                Check("read-only restore returns the original value",
                    Bytes.ReadU16BE(restored.Plain, AchievementTable.SlotOffset(0, 1)) == 38);
            }
            finally
            {
                try { File.SetAttributes(path, FileAttributes.Normal); } catch (IOException) { }
            }
        }

        /// <summary>Two backups in the same second: the "_2" one is the newer one.</summary>
        private static void TestBackupLatestPrefersSameSecondEdition(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "latest");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            string backupDirectory = Path.Combine(directory, "backs");

            string first = Backup.Create(path, backupDirectory, "bak");
            string second = Backup.Create(path, backupDirectory, "bak");

            // Contract level on purpose: two calls may or may not land in the same second,
            // and a slow runner must not turn that into a failure. The ordering property has
            // to hold either way (timestamp first, edition suffix as the tie breaker).
            Check("the second backup counts as newer", Backup.CompareNewer(second, first));
            Check("the ordering is antisymmetric", !Backup.CompareNewer(first, second));
            Check("latest prefers the second backup", Backup.Latest(path, backupDirectory, false) == second);
            Check("latest is not the first one", Backup.Latest(path, backupDirectory, false) != first);

            // Deterministic collision: occupy the exact name the next backup would take, so the
            // edition suffix logic is exercised no matter how fast the machine is.
            string occupied = Backup.PreviewTarget(path, backupDirectory, "bak");
            File.WriteAllBytes(occupied, new byte[0]);
            string resolved = Backup.Create(path, backupDirectory, "bak");
            Check("a taken backup name is not overwritten",
                File.Exists(occupied) && new FileInfo(occupied).Length == 0);
            Check("the collision is resolved with a new name", resolved != occupied && File.Exists(resolved));
        }

        /// <summary>A table mixing valid and out of range rows must not look like a corrupt save.</summary>
        private static void TestMixedOutOfRangeTableIsNotAnError(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "mixed");
            Directory.CreateDirectory(directory);
            string path = NewSyntheticSave(directory, "_savedata1.dat");
            string table = Path.Combine(directory, "mixed-table.csv");
            File.WriteAllText(table,
                "character,slot,count\r\n" +
                "0," + AchievementTable.MaxSlotInRecord.ToString(CultureInfo.InvariantCulture) + ",50\r\n" +
                "0,900,77\r\n");

            string output;
            int first = Capture(delegate
            {
                return Commands.Unlock(CommandLine.Parse(new string[]
                { path, "--table", table, "--no-com", "--backup-dir", Path.Combine(directory, "backs") }));
            }, out output);
            Check("mixed table first run succeeds", first == 0);

            int second = Capture(delegate
            {
                return Commands.Unlock(CommandLine.Parse(new string[]
                { path, "--table", table, "--no-com", "--backup-dir", Path.Combine(directory, "backs") }));
            }, out output);
            Check("mixed table second run is not an error", second == 0);
            Check("mixed table second run says nothing to do",
                output.IndexOf("nothing to do", StringComparison.Ordinal) >= 0);
        }

        /// <summary>diff must not read the other file from offset 0 when lengths differ.</summary>
        private static void TestDiffDoesNotWrapAtDifferentLengths(string workDirectory)
        {
            string directory = Path.Combine(workDirectory, "wrap");
            Directory.CreateDirectory(directory);

            string longer = NewSyntheticSave(directory, "longer.dat");
            byte[] extended = File.ReadAllBytes(longer);
            byte[] shorterBytes = new byte[extended.Length - AchievementTable.PageSize];
            Array.Copy(extended, shorterBytes, shorterBytes.Length);

            byte[] plain = SaveFile.Xor(shorterBytes, BuildSyntheticKey());
            Bytes.WriteU32LE(plain, SaveFile.HeaderLengthOffset, shorterBytes.Length);
            string shorter = Path.Combine(directory, "shorter.dat");
            File.WriteAllBytes(shorter, SaveFile.Xor(plain, BuildSyntheticKey()));

            string output;
            int code = Capture(delegate
            {
                return Commands.Diff(CommandLine.Parse(new string[] { longer, shorter }));
            }, out output);

            Check("diff succeeds across lengths", code == 0);
            // "MB" is at offset 0 of both files; seeing it in a changed-chars column means the
            // XOR wrapped around and read the other buffer from the start.
            Check("diff does not wrap into offset 0", output.IndexOf("4D 42", StringComparison.Ordinal) < 0);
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

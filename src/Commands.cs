using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace MbtlTitleUnlocker
{
    /// <summary>All sub commands. Each returns a process exit code.</summary>
    internal static class Commands
    {
        // ------------------------------------------------------------------ unlock
        public static int Unlock(CommandLine cl)
        {
            string target = cl.RequirePositional(0, "save file path");
            using (SaveLock.Acquire(target)) return UnlockCore(cl);
        }

        private static int UnlockCore(CommandLine cl)
        {
            cl.AssertKnownOptions("period", "max-value", "com-value", "no-com", "dry-run", "no-backup",
                                  "verbose", "backup-dir", "force", "table");
            string savePath = cl.RequirePositional(0, "save file path");
            int period = cl.GetInt("period", SaveFile.DefaultPeriod);
            int maxValue = cl.GetInt("max-value", 255);
            int comValue = cl.GetBool("no-com", false)
                ? 0
                : cl.GetInt("com-value", AchievementTable.ComRatingDefaultValue);
            bool dryRun = cl.GetBool("dry-run", false);
            bool noBackup = cl.GetBool("no-backup", false);
            bool verbose = cl.GetBool("verbose", false);
            string backupDir = cl.GetString("backup-dir", null);

            if (maxValue < 1 || maxValue > 65535) throw new UsageException("--max-value must be 1..65535");
            if (comValue < 0 || comValue > 255) throw new UsageException("--com-value must be 0..255 (0 disables it)");

            AssertGameClosed(cl.GetBool("force", false));

            string tablePath = ResolveTablePath(cl.GetString("table", null));
            List<SlotEntry> entries = AchievementTable.Load(tablePath);
            SaveFile save = SaveFile.Load(savePath, period);
            UnlockPlan plan = UnlockPlan.Build(save, entries, maxValue, comValue);

            Console.WriteLine("save        : " + Path.GetFullPath(savePath));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "size        : {0:N0} bytes, {1} pages of 512 bytes (unchanged)", save.Plain.Length, save.Plain.Length / 512));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "format      : \"{0}\" version {1}, marker 0x{2:X4}, keystream confidence {3:F4} (weakest position {4:F4})",
                SaveFile.Magic, save.Version, save.Marker, save.Confidence, save.MinConfidence));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "table       : {0} ({1} counters, {2} characters)",
                tablePath, entries.Count, CharacterCount(entries)));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "counters    : {0} to raise, {1} already satisfied, {2} out of range",
                plan.Changes.Count, plan.AlreadySatisfied, plan.OutOfRange));
            if (comValue > 0)
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "com ratings : {0} of the 92 per difficulty slots (131-134) set to {1}", plan.ComChanges, comValue));
            else
                Console.WriteLine("com ratings : skipped (--no-com)");

            if (plan.OutOfRange > 0)
            {
                Console.Error.WriteLine();
                Console.Error.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "warning: {0} table entries point outside a character record and were skipped. " +
                    "A slot must be 1..{1} to stay inside the 2048 byte record of its own character.",
                    plan.OutOfRange, AchievementTable.MaxSlotInRecord));
            }

            if (verbose)
            {
                Console.WriteLine();
                foreach (FieldPatch patch in plan.Changes) Console.WriteLine("  " + patch);
            }

            if (dryRun)
            {
                Console.WriteLine();
                Console.WriteLine("dry run - nothing was written.");
                WarnIfLowConfidence(save);
                // A preview always exits 0, so the note has to state exactly what a real run
                // would do - including the two cases where a real run refuses.
                string predicted = PredictRefusal(save, plan, cl.GetBool("force", false));
                if (predicted != null)
                    Console.WriteLine("note        : a real run would refuse - " + predicted + ".");
                return 0;
            }

            // A keystream byte taken from the wrong byte value would write plausible looking
            // garbage, and the post write verification cannot notice (it uses the same key).
            // So a weak position stops the write unless the caller insists. It is only checked
            // when something would actually be written: a no-op run has nothing to protect.
            if (!plan.HasChanges)
            {
                Console.WriteLine();
                // Only complain when not a single table entry could be addressed - a table that
                // mixes good and out of range rows is fine once the good ones are satisfied.
                if (plan.Addressable == 0 && plan.OutOfRange > 0)
                {
                    Console.Error.WriteLine("error: no counter could be addressed in this file - it looks too small or truncated.");
                    return 1;
                }
                Console.WriteLine("nothing to do - every counter is already at or above its target.");
                WarnIfLowConfidence(save);
                return 0;
            }

            if (RefuseWeakKeystream(save, cl.GetBool("force", false))) return 1;

            string backupPath = null;
            if (noBackup)
            {
                Console.WriteLine();
                Console.WriteLine("warning: --no-backup was given, the original state will not be kept");
            }
            else
            {
                backupPath = Backup.Create(savePath, backupDir, "bak");
            }

            plan.Apply(save);
            save.WriteCipher(savePath);

            // Read the file back from disk with a freshly derived keystream: this catches
            // half written files and any keystream mismatch in one step.
            SaveFile verify = SaveFile.Load(savePath, period);
            List<FieldPatch> failed = plan.Verify(verify);

            Console.WriteLine();
            if (backupPath != null) Console.WriteLine("backup      : " + backupPath);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "verify      : {0} of {1} counters readable at target value",
                plan.Changes.Count - failed.Count, plan.Changes.Count));

            if (failed.Count > 0)
            {
                Console.Error.WriteLine();
                Console.Error.WriteLine("error: " + failed.Count + " counter(s) did not stick, the save may be corrupt.");
                if (backupPath != null) Console.Error.WriteLine("restore with: MBTLSave restore \"" + savePath + "\" --file \"" + backupPath + "\"");
                return 1;
            }

            Console.WriteLine();
            Console.WriteLine("done. Start the game and enter a SINGLE PLAY match once - titles are granted by");
            Console.WriteLine("      a runtime check, so browsing the gallery from the main menu shows nothing");
            Console.WriteLine("      until that match happens. Then check the title / achievement lists.");
            Console.WriteLine("note: titles are granted by the game at runtime, so a few conditions that are");
            Console.WriteLine("      recomputed on load (achievement rate, COM rank 130) may still be short.");
            WarnIfLowConfidence(save);
            return 0;
        }

        private static int CharacterCount(IList<SlotEntry> entries)
        {
            bool[] seen = new bool[AchievementTable.MaxCharacter + 1];
            int count = 0;
            foreach (SlotEntry entry in entries)
            {
                if (!seen[entry.Character]) { seen[entry.Character] = true; count++; }
            }
            return count;
        }

        /// <summary>
        /// The single place that decides "a real unlock run would refuse, and why". Used both
        /// by the dry-run note and (indirectly) by the real run, so a preview can never promise
        /// something the real run then contradicts.
        /// </summary>
        private static string PredictRefusal(SaveFile save, UnlockPlan plan, bool force)
        {
            if (plan.Addressable == 0 && plan.OutOfRange > 0)
                return "no counter could be addressed in this file - it looks too small or truncated";

            if (plan.HasChanges && save.WeakPositions.Length > 0 && !force)
                return string.Format(CultureInfo.InvariantCulture,
                    "the keystream looks unreliable ({0} position(s) below {1:F2}, weakest {2:F4})",
                    save.WeakPositions.Length, SaveFile.WeakPositionThreshold, save.MinConfidence);

            return null;
        }

        /// <summary>
        /// Shared gate for every command that writes: a keystream byte derived from a weak
        /// position may be wrong, and the post write check cannot tell (it uses the same key).
        /// Returns true when the write was refused.
        /// </summary>
        private static bool RefuseWeakKeystream(SaveFile save, bool force)
        {
            if (save.WeakPositions.Length == 0 || force) return false;

            Console.Error.WriteLine();
            Console.Error.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "error: {0} keystream position(s) are below {1:F2} confidence (weakest {2:F4}); " +
                "the derived key may be wrong there, which would write wrong values instead of the intended ones.",
                save.WeakPositions.Length, SaveFile.WeakPositionThreshold, save.MinConfidence));
            Console.Error.WriteLine("       positions (first 12): " + JoinPositions(save.WeakPositions));
            Console.Error.WriteLine("       nothing was written. Use --force only if you know the keystream is fine.");
            return true;
        }

        private static void WarnIfLowConfidence(SaveFile save)
        {
            if (save.Confidence < 0.9 || save.MinConfidence < SaveFile.WeakPositionThreshold)
            {
                Console.WriteLine();
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "warning: keystream confidence mean {0:F3} / weakest position {1:F4} - the header check passed,",
                    save.Confidence, save.MinConfidence));
                Console.WriteLine("         but if the game reports a broken save, restore the backup and open an issue.");
            }
        }

        private static string JoinPositions(int[] positions)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < positions.Length && i < 12; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(positions[i].ToString(CultureInfo.InvariantCulture));
            }
            if (positions.Length > 12) sb.Append(", ...");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ info
        public static int Info(CommandLine cl)
        {
            cl.AssertKnownOptions("period", "table");
            string savePath = cl.RequirePositional(0, "save file path");
            int period = cl.GetInt("period", SaveFile.DefaultPeriod);
            SaveFile save = SaveFile.Load(savePath, period);

            Console.WriteLine("file       : " + Path.GetFullPath(savePath));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "size       : {0:N0} bytes (0x{1:X})", save.Plain.Length, save.Plain.Length));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "header     : \"{0}\" version {1}, marker 0x{2:X4}", SaveFile.Magic, save.Version, save.Marker));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "length fld : {0:N0} (file is {1:N0}) {2}", save.StoredLength, save.Plain.Length,
                save.StoredLength == save.Plain.Length ? "- ok" : "- MISMATCH"));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "keystream  : period {0}, mean confidence {1:F4}, weakest position {2:F4}", period, save.Confidence, save.MinConfidence));

            List<SlotEntry> entries = null;
            string tablePath = cl.GetString("table", null);
            if (tablePath != null)
            {
                tablePath = ResolveTablePath(tablePath);
                entries = AchievementTable.Load(tablePath);
            }

            Console.WriteLine();
            Console.WriteLine("chara  achievement%  progress");
            Console.WriteLine("-----  ------------  --------");
            Dictionary<int, int> total = new Dictionary<int, int>();
            Dictionary<int, int> done = new Dictionary<int, int>();
            if (entries != null)
            {
                foreach (SlotEntry entry in entries)
                {
                    int key = entry.Character;
                    if (!total.ContainsKey(key)) { total[key] = 0; done[key] = 0; }
                    total[key] = total[key] + 1;
                    long offset = AchievementTable.SlotOffset(entry.Character, entry.Slot);
                    if (offset + 1 < save.Plain.Length && Bytes.ReadU16BE(save.Plain, offset) >= Math.Min(entry.Count, 255))
                        done[key] = done[key] + 1;
                }
            }

            for (int character = 0; character <= AchievementTable.MaxCharacter; character++)
            {
                long rateOffset = AchievementTable.SlotOffset(character, 1);
                long recordStart = AchievementTable.RecordStart(character);
                if (recordStart + AchievementTable.SlotBaseOffset >= save.Plain.Length) break;
                int rate = Bytes.ReadU16BE(save.Plain, rateOffset);
                string progress = "-";
                if (entries != null && total.ContainsKey(character))
                    progress = done[character].ToString(CultureInfo.InvariantCulture) + "/" + total[character].ToString(CultureInfo.InvariantCulture);
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,5}  {1,12}  {2}", character, rate, progress));
            }
            return 0;
        }

        // ------------------------------------------------------------------ patch
        public static int Patch(CommandLine cl)
        {
            string target = cl.RequirePositional(0, "save file path");
            using (SaveLock.Acquire(target)) return PatchCore(cl);
        }

        private static int PatchCore(CommandLine cl)
        {
            cl.AssertKnownOptions("bytes", "be", "dry-run", "no-backup", "period", "backup-dir", "force");
            string savePath = cl.RequirePositional(0, "save file path");
            string offsetText = cl.RequirePositional(1, "offset (decimal or 0x hex)");
            string valueText = cl.RequirePositional(2, "value (decimal or 0x hex)");

            long offset;
            ulong value;
            try { offset = Bytes.ParseNumber(offsetText); }
            catch (FormatException) { throw new UsageException("offset must be a number, got \"" + offsetText + "\""); }
            // Unsigned on purpose: 0xFFFFFFFFFFFFFFFF and 18446744073709551615 are legal 8 byte
            // values, while the signed parser turns the first into -1 and overflows on the second.
            try { value = Bytes.ParseUnsigned(valueText); }
            catch (FormatException) { throw new UsageException("value must be an unsigned 64 bit integer, got \"" + valueText + "\""); }

            int width = cl.GetInt("bytes", 4);
            if (width < 1 || width > 8) throw new UsageException("--bytes must be 1..8");
            bool bigEndian = cl.GetBool("be", false);
            bool dryRun = cl.GetBool("dry-run", false);
            bool noBackup = cl.GetBool("no-backup", false);
            int period = cl.GetInt("period", SaveFile.DefaultPeriod);

            // Refuse a value that cannot fit before touching the file: writing the low byte of
            // 300 into a 1 byte field used to half-write and then report failure.
            if (width < 8)
            {
                ulong limit = (1UL << (8 * width)) - 1;
                if (value > limit)
                    throw new UsageException(string.Format(CultureInfo.InvariantCulture,
                        "value {0} does not fit in {1} byte(s) (max {2}); nothing was written. Use a wider --bytes.",
                        value, width, limit));
            }

            AssertGameClosed(cl.GetBool("force", false));
            SaveFile save = SaveFile.Load(savePath, period);
            if (offset < 0 || offset + width > save.Plain.Length)
                throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,
                    "offset 0x{0:X} + {1} bytes is outside the {2} byte save", offset, width, save.Plain.Length));

            ulong before = bigEndian ? ReadBig(save.Plain, offset, width) : Bytes.ReadLEUnsigned(save.Plain, offset, width);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "offset 0x{0:X}, width {1}, {2} endian", offset, width, bigEndian ? "big" : "little"));
            Console.WriteLine("before      : " + before.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine("after       : " + value.ToString(CultureInfo.InvariantCulture));

            if (dryRun)
            {
                Console.WriteLine("dry run - nothing was written.");
                // Same wording as unlock, so a preview never disagrees with the real run.
                if (save.WeakPositions.Length > 0 && !cl.GetBool("force", false))
                    Console.WriteLine("note        : a real run would refuse - the keystream looks unreliable (see unlock's message).");
                return 0;
            }

            // patch writes too, so it gets the same keystream gate as unlock: a wrong key byte
            // here would write plausible garbage into an arbitrary field. It runs after the
            // dry-run return so previews behave identically in both commands.
            if (RefuseWeakKeystream(save, cl.GetBool("force", false))) return 1;

            if (bigEndian) WriteBig(save.Plain, offset, value, width);
            else Bytes.WriteLE(save.Plain, offset, value, width);

            string backupPath = noBackup ? null : Backup.Create(savePath, cl.GetString("backup-dir", null), "bak");
            save.WriteCipher(savePath);

            SaveFile verify = SaveFile.Load(savePath, period);
            ulong readBack = bigEndian ? ReadBig(verify.Plain, offset, width) : Bytes.ReadLEUnsigned(verify.Plain, offset, width);
            if (backupPath != null) Console.WriteLine("backup      : " + backupPath);
            Console.WriteLine("read back   : " + readBack.ToString(CultureInfo.InvariantCulture));
            if (readBack != value)
            {
                Console.Error.WriteLine("error: value did not stick");
                return 1;
            }
            return 0;
        }

        private static ulong ReadBig(byte[] buffer, long offset, int width)
        {
            ulong value = 0;
            for (int i = 0; i < width; i++) value = (value << 8) | buffer[offset + i];
            return value;
        }

        /// <summary>
        /// XOR of the two buffers limited to the bytes both of them actually have. Using a
        /// helper that XORs the whole arrays wraps around (b[i % b.Length]) when the files
        /// differ in length, which printed bytes from the start of the other file.
        /// </summary>
        private static string XorHexWithin(byte[] a, byte[] b, long offset, int count)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                long position = offset + i;
                if (position >= a.Length || position >= b.Length) break;
                sb.Append((a[position] ^ b[position]).ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
            }
            return sb.ToString().TrimEnd();
        }

        private static void WriteBig(byte[] buffer, long offset, ulong value, int width)
        {
            for (int i = 0; i < width; i++)
                buffer[offset + i] = (byte)((value >> (8 * (width - 1 - i))) & 0xFF);
        }

        // ------------------------------------------------------------------ backup / restore
        public static int BackupNow(CommandLine cl)
        {
            string target = cl.RequirePositional(0, "save file path");
            using (SaveLock.Acquire(target)) return BackupNowCore(cl);
        }

        private static int BackupNowCore(CommandLine cl)
        {
            cl.AssertKnownOptions("dir", "dry-run");
            string savePath = cl.RequirePositional(0, "save file path");
            if (!File.Exists(savePath)) throw new FileNotFoundException("save file not found: " + savePath);
            string directory = cl.GetString("dir", null);

            if (cl.GetBool("dry-run", false))
            {
                Console.WriteLine("would create: " + Backup.PreviewTarget(savePath, directory, "bak"));
                Console.WriteLine("dry run - nothing was written.");
                return 0;
            }

            string path = Backup.Create(savePath, directory, "bak");
            Console.WriteLine("backup      : " + path);
            return 0;
        }

        public static int BackupList(CommandLine cl)
        {
            cl.AssertKnownOptions("dir");
            string savePath = cl.RequirePositional(0, "save file path");
            string directory = cl.GetString("dir", null);
            List<string> files = Backup.List(savePath, directory);
            Console.WriteLine("folder      : " + Backup.Root(directory));
            if (files.Count == 0)
            {
                Console.WriteLine("no backups for " + Path.GetFileName(savePath) + " yet.");
                return 0;
            }
            foreach (string file in files)
            {
                FileInfo info = new FileInfo(file);
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd HH:mm:ss}  {1,10:N0}  {2,-13} {3}", Backup.TimestampOf(file), info.Length,
                    Backup.IsSafetyCopy(file) ? "safety copy" : "backup", info.Name));
            }
            return 0;
        }

        public static int Restore(CommandLine cl)
        {
            string target = cl.RequirePositional(0, "save file path");
            using (SaveLock.Acquire(target)) return RestoreCore(cl);
        }

        private static int RestoreCore(CommandLine cl)
        {
            cl.AssertKnownOptions("dir", "file", "include-safety", "force", "period", "dry-run");
            string savePath = cl.RequirePositional(0, "save file path");
            string directory = cl.GetString("dir", null);
            string backupPath = cl.GetString("file", null);
            if (backupPath == null)
            {
                backupPath = Backup.Latest(savePath, directory, cl.GetBool("include-safety", false));
                if (backupPath == null)
                    throw new InvalidOperationException("no backup found in " + Backup.Root(directory) + " for " + Path.GetFileName(savePath));
            }
            if (!File.Exists(backupPath)) throw new FileNotFoundException("backup not found: " + backupPath);

            // Restoring a file onto itself is a no-op; say so instead of quietly making a
            // safety copy and "restoring" the current state over itself.
            if (string.Equals(Path.GetFullPath(backupPath), Path.GetFullPath(savePath), StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("nothing to do - the backup and the save are the same file.");
                return 0;
            }

            if (cl.GetBool("dry-run", false))
            {
                Console.WriteLine("would restore: " + backupPath);
                Console.WriteLine("           -> " + Path.GetFullPath(savePath));
                if (File.Exists(savePath))
                    Console.WriteLine("would keep the current save as a safety copy first");
                Console.WriteLine("dry run - nothing was written.");
                return 0;
            }

            AssertGameClosed(cl.GetBool("force", false));
            int period = cl.GetInt("period", SaveFile.DefaultPeriod);

            // Validate the backup *before* it replaces anything: copying first and checking
            // afterwards would destroy a good save when the backup is truncated or foreign.
            SaveFile candidate = SaveFile.Load(backupPath, period);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "backup ok  : version {0}, {1:N0} bytes, keystream confidence {2:F4}",
                candidate.Version, candidate.Plain.Length, candidate.Confidence));

            if (File.Exists(savePath))
            {
                string safety = Backup.Create(savePath, directory, "before_restore");
                Console.WriteLine("current save kept as: " + safety);
            }
            // Write through the same atomic path as unlock/patch: it clears the read-only flag
            // for the swap, restores it afterwards and cleans up its temp file. A plain
            // File.Copy onto a read-only save failed with access denied.
            SaveFile.WriteAtomic(savePath, File.ReadAllBytes(backupPath));
            Console.WriteLine("restored    : " + backupPath);
            Console.WriteLine("           -> " + Path.GetFullPath(savePath));

            SaveFile check = SaveFile.Load(savePath, period);
            if (check.Plain.Length != candidate.Plain.Length)
            {
                Console.Error.WriteLine("error: the restored file is not the size of the backup");
                return 1;
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "verify      : ok, version {0}, {1:N0} bytes", check.Version, check.Plain.Length));
            return 0;
        }

        // ------------------------------------------------------------------ format research
        public static int Derive(CommandLine cl)
        {
            cl.AssertKnownOptions("period", "out");
            string savePath = cl.RequirePositional(0, "save file path");
            int period = cl.GetInt("period", SaveFile.DefaultPeriod);
            string outPath = cl.GetString("out", null);

            byte[] cipher = File.ReadAllBytes(savePath);
            double confidence;
            byte[] key = SaveFile.DeriveKey(cipher, period, out confidence);
            byte[] head = SaveFile.Xor(cipher, key);
            string magic = Encoding.ASCII.GetString(head, 0, Math.Min(16, head.Length));

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "file        : {0} ({1:N0} bytes)", Path.GetFullPath(savePath), cipher.Length));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "period      : {0} ({1} blocks)", period, cipher.Length / period));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "confidence  : {0:F4}", confidence));
            Console.WriteLine("header      : \"" + magic.TrimEnd('\0') + "\"");
            Console.WriteLine("key[0..32)  : " + Bytes.Hex(key, 0, Math.Min(32, key.Length)));
            if (outPath != null)
            {
                File.WriteAllBytes(outPath, key);
                Console.WriteLine("written     : " + outPath);
            }
            return magic.StartsWith(SaveFile.Magic, StringComparison.Ordinal) ? 0 : 1;
        }

        public static int Decrypt(CommandLine cl)
        {
            cl.AssertKnownOptions("encrypt");
            string savePath = cl.RequirePositional(0, "save file path");
            string keyPath = cl.RequirePositional(1, "keystream file");
            bool encrypt = cl.GetBool("encrypt", false);
            string outPath = cl.RequirePositional(2, "output file");

            byte[] data = File.ReadAllBytes(savePath);
            byte[] key = File.ReadAllBytes(keyPath);
            if (key.Length == 0) throw new InvalidDataException("keystream file is empty: " + keyPath);
            File.WriteAllBytes(outPath, SaveFile.Xor(data, key));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0} {1:N0} bytes -> {2}", encrypt ? "encrypted" : "decrypted", data.Length, outPath));
            return 0;
        }

        public static int Dump(CommandLine cl)
        {
            cl.AssertKnownOptions("period");
            string savePath = cl.RequirePositional(0, "save file path");
            string offsetText = cl.RequirePositional(1, "offset");
            string lengthText = cl.RequirePositional(2, "length");
            long offset, length;
            try { offset = Bytes.ParseNumber(offsetText); length = Bytes.ParseNumber(lengthText); }
            catch (FormatException) { throw new UsageException("offset and length must be numbers"); }

            SaveFile save = SaveFile.Load(savePath, cl.GetInt("period", SaveFile.DefaultPeriod));
            long end = Math.Min(save.Plain.Length, offset + length);
            for (long row = offset; row < end; row += 16)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("0x").Append(row.ToString("X8", CultureInfo.InvariantCulture)).Append("  ");
                for (int i = 0; i < 16; i++)
                {
                    if (row + i < end) sb.Append(save.Plain[row + i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
                    else sb.Append("   ");
                    if (i == 7) sb.Append(' ');
                }
                sb.Append(" |").Append(Bytes.Printable(save.Plain, row, (int)Math.Min(16, end - row))).Append('|');
                Console.WriteLine(sb.ToString());
            }
            return 0;
        }

        public static int Diff(CommandLine cl)
        {
            cl.AssertKnownOptions("period", "max-gap");
            string pathA = cl.RequirePositional(0, "first save");
            string pathB = cl.RequirePositional(1, "second save");
            int period = cl.GetInt("period", SaveFile.DefaultPeriod);
            int maxGap = cl.GetInt("max-gap", 3);

            SaveFile a = SaveFile.Load(pathA, period);
            SaveFile b = SaveFile.Load(pathB, period);
            int common = Math.Min(a.Plain.Length, b.Plain.Length);
            int total = Math.Max(a.Plain.Length, b.Plain.Length);

            int different = 0;
            for (int i = 0; i < common; i++) if (a.Plain[i] != b.Plain[i]) different++;
            int tail = total - common;      // bytes only one of the two files has

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "A           : {0} ({1:N0} bytes)", Path.GetFileName(pathA), a.Plain.Length));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "B           : {0} ({1:N0} bytes)", Path.GetFileName(pathB), b.Plain.Length));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "differences : {0:N0} bytes ({1:F3}%)", different + tail, total == 0 ? 0 : 100.0 * (different + tail) / total));
            if (tail > 0)
            {
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "length      : files differ in size by {0:N0} bytes - those bytes count as different and are not compared", tail));
            }
            if (different + tail == 0) return 0;

            Console.WriteLine();
            Console.WriteLine("offset      len  A                               B                               changed chars");
            Console.WriteLine("-------------------------------------------------------------------------------------------");

            int shown = 0;
            int index = 0;
            while (index < common && shown < 200)
            {
                if (a.Plain[index] == b.Plain[index]) { index++; continue; }
                int start = index;
                int last = index;
                while (index < common)
                {
                    if (a.Plain[index] != b.Plain[index]) last = index;
                    else if (index - last > maxGap) break;
                    index++;
                }
                int shownStart = Math.Max(0, start - 1);
                int count = Math.Min(48, last + 2 - shownStart);
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "0x{0:X8}  {1,3}  {2,-30}  {3,-30}  {4}",
                    shownStart, count,
                    Bytes.Hex(a.Plain, shownStart, count),
                    Bytes.Hex(b.Plain, shownStart, count),
                    XorHexWithin(a.Plain, b.Plain, start, count)));
                if (last + 2 - shownStart > 48)
                {
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "            ... block 0x{0:X8}..0x{1:X8} continues, {2} more bytes",
                        shownStart + 48, last, last + 2 - shownStart - 48));
                }
                shown++;
            }
            if (tail > 0)
            {
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "0x{0:X8}  {1,3}  (only one file has bytes here)", common, Math.Min(48, tail)));
            }
            if (shown >= 200) Console.WriteLine("... output truncated at 200 blocks");
            return 0;
        }

        // ------------------------------------------------------------------ helpers
        /// <summary>
        /// Test seam: replaced by the self test to exercise the "cannot read the process list"
        /// branch, which is hard to trigger for real.
        /// </summary>
        internal static Func<string, Process[]> ProcessLookup;

        private static Process[] LookupProcesses(string name)
        {
            Func<string, Process[]> custom = ProcessLookup;
            return custom != null ? custom(name) : Process.GetProcessesByName(name);
        }

        /// <summary>
        /// Refuses to write while the game is running - it rewrites the save on exit and would
        /// throw these changes away.
        ///
        /// Fails closed: if the process list cannot be read at all (restricted environment,
        /// blocked by a security tool), the write is refused instead of being allowed through.
        /// The caller can still pass --force after checking by hand.
        /// </summary>
        public static void AssertGameClosed(bool force)
        {
            if (force) return;      // the caller explicitly accepted the risk

            Process[] running;
            try
            {
                running = LookupProcesses("MBTL");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "could not check whether MBTL.exe is running (" + ex.GetType().Name + ": " + ex.Message + "). " +
                    "Make sure the game is completely closed, then re-run with --force. Nothing was written.");
            }

            if (running.Length > 0)
                throw new InvalidOperationException(
                    "MBTL.exe is running. Close the game completely first - it rewrites the save on exit " +
                    "and would overwrite these changes. (use --force to ignore)");
        }

        public static string ResolveTablePath(string explicitPath)
        {
            if (!string.IsNullOrEmpty(explicitPath))
            {
                if (!File.Exists(explicitPath)) throw new FileNotFoundException("achievement table not found: " + explicitPath);
                return Path.GetFullPath(explicitPath);
            }

            string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string current = Directory.GetCurrentDirectory();
            string[] candidates = new string[]
            {
                Path.Combine(appDirectory, "data", "achievement-slots.csv"),
                Path.Combine(appDirectory, "..", "data", "achievement-slots.csv"),
                Path.Combine(current, "data", "achievement-slots.csv"),
                Path.Combine(current, "..", "data", "achievement-slots.csv"),
            };
            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }

            StringBuilder message = new StringBuilder("could not find data\\achievement-slots.csv, looked in:");
            foreach (string candidate in candidates) message.Append("\n  ").Append(Path.GetFullPath(candidate));
            message.Append("\npass --table <path> to point at the table explicitly.");
            throw new FileNotFoundException(message.ToString());
        }
    }
}

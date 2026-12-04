using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MbtlTitleUnlocker
{
    /// <summary>
    /// Timestamped copies of the save, kept outside the game folder so nothing extra shows
    /// up in the Steam library. Files are named
    /// "&lt;save name&gt;.&lt;path hash&gt;.bak_&lt;yyyyMMdd_HHmmss&gt;" so several Steam
    /// accounts can share one backup folder.
    /// </summary>
    internal static class Backup
    {
        public const string FolderName = "MbtlTitleUnlocker";

        public static string DefaultRoot()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local)) local = Path.GetTempPath();
            return Path.Combine(Path.Combine(local, FolderName), "backups");
        }

        public static string Root(string directoryOverride)
        {
            return string.IsNullOrEmpty(directoryOverride) ? DefaultRoot() : Path.GetFullPath(directoryOverride);
        }

        public static string Create(string savePath, string directoryOverride, string tag)
        {
            string root = Root(directoryOverride);

            // A raw "access denied" from the OS leaves a user with no idea what to do, and this
            // is the first thing the tool does when it touches the disk.
            try
            {
                Directory.CreateDirectory(root);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException(
                    "cannot create the backup folder \"" + root + "\" (" + ex.Message + ").\n" +
                    "Choose a folder you can write to with --backup-dir <dir>, or run the tool as the user that owns the save.\n" +
                    "The save was not touched.", ex);
            }
            catch (IOException ex)
            {
                throw new IOException(
                    "cannot create the backup folder \"" + root + "\" (" + ex.Message + ").\n" +
                    "Choose an existing, writable folder with --backup-dir <dir>.\n" +
                    "The save was not touched.", ex);
            }

            string suffix = string.IsNullOrEmpty(tag) ? "bak" : tag;
            string baseName = FileNamePrefix(savePath) + "." + suffix + "_" + Timestamp();

            // The name has one second resolution, so two writes inside the same second would
            // otherwise overwrite the earlier backup and lose the only copy of that state.
            string target = Path.Combine(root, baseName);
            for (int edition = 2; File.Exists(target); edition++)
            {
                if (edition > 99)
                    throw new IOException("refusing to write more than 99 backups in one second into " + root);
                target = Path.Combine(root, baseName + "_" + edition.ToString(CultureInfo.InvariantCulture));
            }

            try
            {
                File.Copy(savePath, target, false);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException(
                    "cannot write the backup file \"" + target + "\" (" + ex.Message + ").\n" +
                    "Choose a folder you can write to with --backup-dir <dir>. The save was not touched.", ex);
            }
            catch (IOException ex)
            {
                throw new IOException(
                    "cannot write the backup file \"" + target + "\" (" + ex.Message + ").\n" +
                    "Free up space or choose another folder with --backup-dir <dir>. The save was not touched.", ex);
            }

            // File.Copy keeps the source attributes; a read only save would leave an
            // unwritable backup behind.
            try
            {
                FileAttributes attributes = File.GetAttributes(target);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(target, attributes & ~FileAttributes.ReadOnly);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            return target;
        }

        public static List<string> List(string savePath, string directoryOverride)
        {
            List<string> found = new List<string>();
            string root = Root(directoryOverride);
            if (!Directory.Exists(root)) return found;

            // Match on the path hash only: the file name in the pattern would break for the
            // same save reached through another spelling (8.3 short name, different case).
            string pattern = "*." + PathHash(savePath) + ".*";
            foreach (string file in Directory.GetFiles(root, pattern))
            {
                string name = Path.GetFileName(file);
                if (name.IndexOf(".bak_", StringComparison.Ordinal) >= 0 ||
                    name.IndexOf(".before_restore_", StringComparison.Ordinal) >= 0)
                {
                    found.Add(file);
                }
            }
            found.Sort(StringComparer.OrdinalIgnoreCase);
            return found;
        }

        /// <summary>Name a backup would get right now, without creating anything.</summary>
        public static string PreviewTarget(string savePath, string directoryOverride, string tag)
        {
            string root = Root(directoryOverride);
            string suffix = string.IsNullOrEmpty(tag) ? "bak" : tag;
            string baseName = FileNamePrefix(savePath) + "." + suffix + "_" + Timestamp();
            string target = Path.Combine(root, baseName);
            for (int edition = 2; File.Exists(target); edition++)
                target = Path.Combine(root, baseName + "_" + edition.ToString(CultureInfo.InvariantCulture));
            return target;
        }

        /// <summary>
        /// True for the copies taken right before a restore ("before_restore"). They record
        /// the state that was about to be thrown away, so they must never be picked as the
        /// source of an automatic restore - doing that would undo an earlier restore.
        /// </summary>
        public static bool IsSafetyCopy(string backupPath)
        {
            return Path.GetFileName(backupPath).IndexOf(".before_restore_", StringComparison.Ordinal) >= 0;
        }

        public static string Latest(string savePath, string directoryOverride, bool includeSafetyCopies)
        {
            List<string> files = List(savePath, directoryOverride);
            if (files.Count == 0) return null;

            string best = null;
            foreach (string file in files)
            {
                if (!includeSafetyCopies && IsSafetyCopy(file)) continue;
                // Newest first by (second, edition): two backups can share a second, and the
                // "_2" one is the later of the two.
                if (best == null || CompareNewer(file, best)) best = file;
            }
            return best;
        }

        /// <summary>
        /// True when <paramref name="candidate"/> was taken after <paramref name="other"/>.
        /// Order: name timestamp, then the "_2/_3" edition, then the real creation time - a
        /// backup and a safety copy made in the same second share the first two keys.
        /// </summary>
        public static bool CompareNewer(string candidate, string other)
        {
            DateTime left = TimestampOf(candidate);
            DateTime right = TimestampOf(other);
            if (left != right) return left > right;

            int leftEdition = EditionOf(candidate);
            int rightEdition = EditionOf(other);
            if (leftEdition != rightEdition) return leftEdition > rightEdition;

            return CreatedUtc(candidate) > CreatedUtc(other);
        }

        private static DateTime CreatedUtc(string path)
        {
            try { return File.GetCreationTimeUtc(path); }
            catch (IOException) { return DateTime.MinValue; }
            catch (UnauthorizedAccessException) { return DateTime.MinValue; }
        }

        /// <summary>The "1, 2, 3..." suffix used when several backups land in the same second.</summary>
        public static int EditionOf(string backupPath)
        {
            string name = Path.GetFileName(backupPath);
            System.Text.RegularExpressions.Match match =
                System.Text.RegularExpressions.Regex.Match(name, @"_\d{8}_\d{6}_(\d+)$");
            int edition;
            if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out edition))
            {
                return edition;
            }
            return 1;
        }

        /// <summary>
        /// Creation time taken from the file name. File.Copy keeps the original
        /// LastWriteTime, so the timestamp in the name is the only reliable order.
        /// </summary>
        public static DateTime TimestampOf(string backupPath)
        {
            string name = Path.GetFileName(backupPath);   // keep ".bak_" style dots
            System.Text.RegularExpressions.Match match =
                System.Text.RegularExpressions.Regex.Match(name, @"_(\d{8}_\d{6})(_\d+)?$");
            DateTime parsed;
            if (match.Success && DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMdd_HHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
            {
                return parsed;
            }
            try { return File.GetLastWriteTime(backupPath); }
            catch (IOException) { return DateTime.MinValue; }
        }

        private static string FileNamePrefix(string savePath)
        {
            return Path.GetFileName(savePath) + "." + PathHash(savePath);
        }

        /// <summary>
        /// FNV-1a of the normalised full path. Used both for the backup name and, on its own,
        /// for matching backups, so a path alias still finds the files it created.
        /// </summary>
        private static string PathHash(string savePath)
        {
            string full = Path.GetFullPath(savePath).ToLowerInvariant();
            uint hash = 2166136261;                     // FNV-1a
            foreach (char c in full)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return hash.ToString("x8", CultureInfo.InvariantCulture);
        }

        private static string Timestamp()
        {
            return DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        }
    }
}

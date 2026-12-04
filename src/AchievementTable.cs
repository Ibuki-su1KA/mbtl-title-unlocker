using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MbtlTitleUnlocker
{
    /// <summary>One row of the achievement table: "raise slot N of character C to COUNT".</summary>
    internal sealed class SlotEntry
    {
        public readonly int Character;
        public readonly int Slot;
        public readonly int Count;

        public SlotEntry(int character, int slot, int count)
        {
            Character = character;
            Slot = slot;
            Count = count;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "chara {0} slot {1} -> {2}", Character, Slot, Count);
        }
    }

    /// <summary>
    /// Where the counters live inside the save.
    ///
    /// The plaintext is a flat array of 512 byte "pages". Starting at page 44, every
    /// character owns a 4 page (2048 byte) record. Inside a record the achievement
    /// counters form a big endian u16 array that starts at record offset 0x108, where
    /// the index is (savedataSlot - 1).
    /// </summary>
    internal static class AchievementTable
    {
        public const int PageSize = 512;
        public const int RecordsStartPage = 44;
        public const int PagesPerCharacter = 4;
        public const int SlotBaseOffset = 0x108;
        public const int MaxCharacter = 22;
        public const int MaxSlot = 1023;

        /// <summary>
        /// Highest slot number whose two bytes still fit inside one 2048 byte character
        /// record: (4 * 512 - 0x108) / 2 = 892. The game's numbering goes to 1023, but a
        /// counter above this would spill into the next character's record, so it is refused.
        /// </summary>
        public const int MaxSlotInRecord = (PagesPerCharacter * PageSize - SlotBaseOffset) / 2;

        // Slots 131..134 hold the per difficulty COM rating accomplishments.
        // Slot 130 (the "COM rating" itself) is recomputed by the game and cannot be faked.
        public const int ComRatingFirstSlot = 131;
        public const int ComRatingLastSlot = 134;
        public const int ComRatingDefaultValue = 8;

        public static long RecordStart(int character)
        {
            return (long)(RecordsStartPage + PagesPerCharacter * character) * PageSize;
        }

        public static long RecordEnd(int character)
        {
            return RecordStart(character) + (long)PagesPerCharacter * PageSize;
        }

        public static long SlotOffset(int character, int slot)
        {
            return RecordStart(character) + SlotBaseOffset + 2L * (slot - 1);
        }

        /// <summary>
        /// Loads "character,slot,count" rows. Blank lines, "#" comments and a header row are
        /// ignored. Duplicated (character, slot) pairs keep the largest count.
        /// Fields are split with quote handling, so a quoted field that contains a comma
        /// stays one field (and therefore gets skipped instead of being misread as numbers).
        /// </summary>
        public static List<SlotEntry> Load(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("achievement table not found: " + path);

            Dictionary<string, SlotEntry> byKey = new Dictionary<string, SlotEntry>();
            List<string> order = new List<string>();
string[] lines = ReadAllLinesSmart(path);

            for (int lineNumber = 0; lineNumber < lines.Length; lineNumber++)
            {
                string line = lines[lineNumber].Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;

                List<string> parts = SplitCsvLine(line);
                if (parts.Count < 3) continue;

                int character, slot, count;
                if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out character) ||
                    !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out slot) ||
                    !int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                {
                    continue; // header row, quoted text or junk
                }

                if (character < 0 || character > MaxCharacter) continue;
                if (slot < 1 || slot > MaxSlot) continue;
                if (count <= 0) continue;

                string key = character.ToString(CultureInfo.InvariantCulture) + "|" + slot.ToString(CultureInfo.InvariantCulture);
                SlotEntry existing;
                if (byKey.TryGetValue(key, out existing))
                {
                    if (count > existing.Count) byKey[key] = new SlotEntry(character, slot, count);
                }
                else
                {
                    byKey[key] = new SlotEntry(character, slot, count);
                    order.Add(key);
                }
            }

            if (order.Count == 0)
                throw new InvalidDataException("achievement table has no usable rows: " + path);

            List<SlotEntry> result = new List<SlotEntry>(order.Count);
            foreach (string key in order) result.Add(byKey[key]);
            return result;
        }

        /// <summary>
        /// Reads a text file as UTF-8 or UTF-16. Excel writes "Unicode text" as UTF-16 LE with a
        /// BOM, and some editors drop the BOM; both used to come back as garbage and the table
        /// looked empty.
        /// </summary>
        private static string[] ReadAllLinesSmart(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            string text;

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                text = System.Text.Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                text = System.Text.Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                text = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            else
            {
                int zeros = 0;
                for (int i = 0; i < bytes.Length; i++) if (bytes[i] == 0) zeros++;
                // UTF-16 without a BOM shows a zero byte in every other position.
                text = zeros > bytes.Length / 4
                    ? System.Text.Encoding.Unicode.GetString(bytes)
                    : System.Text.Encoding.UTF8.GetString(bytes);
            }

            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        /// <summary>Minimal CSV split: double quotes group a field, "" inside quotes is a literal quote.</summary>
        private static List<string> SplitCsvLine(string line)
        {
            List<string> fields = new List<string>();
            System.Text.StringBuilder current = new System.Text.StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else current.Append(c);
                }
                else if (c == '"') inQuotes = true;
                else if (c == ',') { fields.Add(current.ToString()); current.Length = 0; }
                else current.Append(c);
            }
            fields.Add(current.ToString());
            return fields;
        }
    }
}

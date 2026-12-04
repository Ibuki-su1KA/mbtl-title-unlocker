using System;
using System.Collections.Generic;
using System.Globalization;

namespace MbtlTitleUnlocker
{
    /// <summary>A single counter that has to be raised.</summary>
    internal sealed class FieldPatch
    {
        public readonly long Offset;
        public readonly int Target;
        public readonly int Before;
        public readonly string Kind;   // "slot" or "com"
        public readonly int Character;
        public readonly int Slot;

        public FieldPatch(long offset, int target, int before, string kind, int character, int slot)
        {
            Offset = offset;
            Target = target;
            Before = before;
            Kind = kind;
            Character = character;
            Slot = slot;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0} chara {1,2} slot {2,4}: 0x{3:X6} {4} -> {5}",
                Kind, Character, Slot, Offset, Before, Target);
        }
    }

    /// <summary>
    /// The full set of writes for one unlock run. Counters are only ever raised, never
    /// lowered, so running the tool twice is harmless and existing progress is kept.
    /// </summary>
    internal sealed class UnlockPlan
    {
        public readonly List<FieldPatch> Changes = new List<FieldPatch>();
        public int AlreadySatisfied;
        public int OutOfRange;
        public int TableEntries;
        public int ComChanges;

        /// <summary>Table entries whose address landed inside a real record (satisfied or not).</summary>
        public int Addressable;

        public bool HasChanges { get { return Changes.Count > 0; } }

        public static UnlockPlan Build(SaveFile save, IList<SlotEntry> entries, int maxValue, int comValue)
        {
            UnlockPlan plan = new UnlockPlan();
            plan.TableEntries = entries.Count;

            foreach (SlotEntry entry in entries)
            {
                int target = Math.Min(entry.Count, maxValue);
                int before;
                if (!plan.TryRead(save, entry.Character, entry.Slot, out before)) { plan.OutOfRange++; continue; }
                plan.Addressable++;
                if (before >= target) { plan.AlreadySatisfied++; continue; }
                plan.Changes.Add(new FieldPatch(
                    AchievementTable.SlotOffset(entry.Character, entry.Slot),
                    target, before, "slot", entry.Character, entry.Slot));
            }

            if (comValue > 0)
            {
                for (int character = 0; character <= AchievementTable.MaxCharacter; character++)
                {
                    for (int slot = AchievementTable.ComRatingFirstSlot; slot <= AchievementTable.ComRatingLastSlot; slot++)
                    {
                        int before;
                        if (!plan.TryRead(save, character, slot, out before)) { plan.OutOfRange++; continue; }
                        if (before >= comValue) continue;
                        plan.Changes.Add(new FieldPatch(
                            AchievementTable.SlotOffset(character, slot),
                            comValue, before, "com", character, slot));
                        plan.ComChanges++;
                    }
                }
            }

            return plan;
        }

        /// <summary>
        /// Address check: a counter must live inside its own character record. Slots past the
        /// end of the 2048 byte record would land in the next character's data, so they are
        /// refused instead of being written.
        /// </summary>
        private bool TryRead(SaveFile save, int character, int slot, out int value)
        {
            long offset = AchievementTable.SlotOffset(character, slot);
            long firstSlot = AchievementTable.RecordStart(character) + AchievementTable.SlotBaseOffset;
            long recordEnd = AchievementTable.RecordEnd(character);

            value = 0;
            if (offset < firstSlot || offset + 2 > recordEnd) return false;
            if (offset + 2 > save.Plain.Length) return false;
            if (recordEnd > save.Plain.Length) return false;

            value = Bytes.ReadU16BE(save.Plain, offset);
            return true;
        }

        public void Apply(SaveFile save)
        {
            foreach (FieldPatch patch in Changes)
                Bytes.WriteU16BE(save.Plain, patch.Offset, patch.Target);
        }

        /// <summary>
        /// Reads every changed field back and reports the fields that did not land on exactly
        /// the intended value. Equality (not ">=") matters: a field written too high would
        /// still satisfy "at least the target" while being wrong.
        /// </summary>
        public List<FieldPatch> Verify(SaveFile save)
        {
            List<FieldPatch> failed = new List<FieldPatch>();
            foreach (FieldPatch patch in Changes)
            {
                long offset = patch.Offset;
                if (offset + 1 >= save.Plain.Length) { failed.Add(patch); continue; }
                if (Bytes.ReadU16BE(save.Plain, offset) != patch.Target) failed.Add(patch);
            }
            return failed;
        }
    }
}

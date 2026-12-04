using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace MbtlTitleUnlocker
{
    /// <summary>
    /// Serialises write commands that target the same save file. Two MBTLSave processes
    /// editing one save at the same time would otherwise interleave their read-modify-write
    /// cycles (each command decrypts, edits and re-encrypts the whole file).
    ///
    /// The lock is a named mutex derived from the full path, so it also covers the case where
    /// one instance runs from the launcher and another from a shell.
    /// </summary>
    internal sealed class SaveLock : IDisposable
    {
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

        private Mutex _mutex;
        private bool _owned;

        private SaveLock(Mutex mutex)
        {
            _mutex = mutex;
            _owned = true;
        }

        public static SaveLock Acquire(string savePath)
        {
            return Acquire(savePath, DefaultTimeout);
        }

        public static SaveLock Acquire(string savePath, TimeSpan timeout)
        {
            Mutex mutex = new Mutex(false, NameFor(savePath));
            bool owned;
            try
            {
                owned = mutex.WaitOne(timeout);
            }
            catch (AbandonedMutexException)
            {
                // the other process died while holding it - we now own a consistent state
                owned = true;
            }
            catch (Exception)
            {
                mutex.Close();
                throw;
            }

            if (!owned)
            {
                mutex.Close();
                throw new InvalidOperationException(
                    "another MBTLSave instance is working on this save file right now. " +
                    "Close it (or wait a few seconds) and try again. Nothing was written.");
            }
            return new SaveLock(mutex);
        }

        public void Dispose()
        {
            if (_mutex == null) return;
            if (_owned)
            {
                try { _mutex.ReleaseMutex(); }
                catch (ApplicationException) { }
                _owned = false;
            }
            _mutex.Close();
            _mutex = null;
        }

        /// <summary>Stable name for a path; mutex names may not contain path separators.</summary>
        internal static string NameFor(string savePath)
        {
            string full;
            try { full = Path.GetFullPath(savePath).ToLowerInvariant(); }
            catch (Exception) { full = savePath.ToLowerInvariant(); }

            uint hash = 2166136261;                       // FNV-1a
            foreach (char c in full)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return "MBTLSave_save_" + hash.ToString("x8", CultureInfo.InvariantCulture);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;

namespace MbtlTitleUnlocker
{
    /// <summary>Raised for bad command line usage; the entry point turns it into exit code 2.</summary>
    internal sealed class UsageException : Exception
    {
        public UsageException(string message) : base(message) { }
    }

    /// <summary>
    /// Minimal option parser: positional arguments plus "--name value", "--name=value"
    /// and bare boolean "--flag". Everything is case insensitive.
    /// </summary>
    internal sealed class CommandLine
    {
        private readonly Dictionary<string, string> _options =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _positional = new List<string>();

        public IList<string> Positional { get { return _positional; } }
        public bool Has(string name) { return _options.ContainsKey(name); }

        public static CommandLine Parse(string[] args)
        {
            CommandLine cl = new CommandLine();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.Length > 2 && arg.StartsWith("--", StringComparison.Ordinal))
                {
                    string name = arg.Substring(2);
                    string value = "1";
                    int eq = name.IndexOf('=');
                    if (eq > 0)
                    {
                        value = name.Substring(eq + 1);
                        name = name.Substring(0, eq);
                    }
                    else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        value = args[++i];
                    }
                    cl._options[name.ToLowerInvariant()] = value;
                }
                else
                {
                    cl._positional.Add(arg);
                }
            }
            return cl;
        }

        public string GetString(string name, string fallback)
        {
            string value;
            return _options.TryGetValue(name, out value) ? value : fallback;
        }

        public long GetNumber(string name, long fallback)
        {
            string value;
            if (!_options.TryGetValue(name, out value)) return fallback;
            try { return Bytes.ParseNumber(value); }
            catch (FormatException) { throw new UsageException("--" + name + " expects a number, got \"" + value + "\""); }
        }

        public int GetInt(string name, int fallback)
        {
            long value = GetNumber(name, fallback);
            if (value < int.MinValue || value > int.MaxValue)
                throw new UsageException("--" + name + " is outside the supported range");
            return (int)value;
        }

        /// <summary>True when the flag is absent; "--flag 0" / "--flag false" also turn it off.</summary>
        public bool GetBool(string name, bool fallback)
        {
            string value;
            if (!_options.TryGetValue(name, out value)) return fallback;
            value = value.Trim();
            if (value.Length == 0) return true;
            if (value == "0") return false;
            if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(value, "no", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>
        /// Refuses options the command does not implement. Without this a flag such as
        /// --dry-run on a command that never implemented it was accepted and silently ignored,
        /// which looks exactly like "the preview ran".
        /// </summary>
        public void AssertKnownOptions(params string[] allowed)
        {
            foreach (string name in _options.Keys)
            {
                bool known = false;
                foreach (string candidate in allowed)
                {
                    if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
                }
                if (!known)
                    throw new UsageException("--" + name + " is not an option of this command (known: --" +
                        string.Join(", --", allowed) + ")");
            }
        }

        public string RequirePositional(int index, string what)        {
            if (_positional.Count <= index)
                throw new UsageException("missing " + what);
            return _positional[index];
        }

        public string OptionalPositional(int index)
        {
            return _positional.Count > index ? _positional[index] : null;
        }

    }
}

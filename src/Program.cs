using System;

namespace MbtlTitleUnlocker
{
    /// <summary>Command line entry point.</summary>
    internal static class Program
    {
        internal const string ToolName = "MBTLSave";
        internal const string ToolVersion = "1.0.6";

        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 2;
            }

            string command = args[0].ToLowerInvariant();
            string[] rest = new string[args.Length - 1];
            Array.Copy(args, 1, rest, 0, rest.Length);

            try
            {
                CommandLine cl = CommandLine.Parse(rest);
                switch (command)
                {
                    case "unlock": return Commands.Unlock(cl);
                    case "info": return Commands.Info(cl);
                    case "patch": return Commands.Patch(cl);
                    case "backup": return Commands.BackupNow(cl);
                    case "backups": return Commands.BackupList(cl);
                    case "restore": return Commands.Restore(cl);
                    case "derive": return Commands.Derive(cl);
                    case "decrypt": return Commands.Decrypt(cl);
                    case "dump": return Commands.Dump(cl);
                    case "diff": return Commands.Diff(cl);
                    case "selftest": return SelfTest.Run(cl);
                    case "help":
                    case "-h":
                    case "--help":
                        PrintUsage();
                        return 0;
                    case "version":
                    case "-v":
                    case "--version":
                        Console.WriteLine(ToolName + " " + ToolVersion);
                        return 0;
                    default:
                        Console.Error.WriteLine("error: unknown command \"" + args[0] + "\"");
                        Console.Error.WriteLine();
                        PrintUsage();
                        return 2;
                }
            }
            catch (UsageException ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                Console.Error.WriteLine("run \"" + ToolName + " --help\" for usage");
                return 2;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                return 1;
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine(ToolName + " " + ToolVersion + " - MELTY BLOOD: TYPE LUMINA save / title unlock tool");
            Console.WriteLine();
            Console.WriteLine("USAGE");
            Console.WriteLine("  " + ToolName + " <command> [arguments] [options]");
            Console.WriteLine();
            Console.WriteLine("COMMANDS");
            Console.WriteLine("  unlock <save>              Raise every achievement counter in the table.");
            Console.WriteLine("      --table <csv>          Counter table (default: data\\achievement-slots.csv).");
            Console.WriteLine("      --com-value <n>        Value for the per difficulty COM slots 131-134 (default 8).");
            Console.WriteLine("      --no-com               Leave the COM slots alone.");
            Console.WriteLine("      --max-value <n>        Upper bound for a counter (default 255).");
            Console.WriteLine("      --dry-run              Report what would change, write nothing.");
            Console.WriteLine("      --no-backup            Skip the automatic backup (not recommended).");
            Console.WriteLine("      --backup-dir <dir>     Where backups go (default: %LOCALAPPDATA%\\MbtlTitleUnlocker\\backups).");
            Console.WriteLine("      --verbose              List every counter that gets raised.");
            Console.WriteLine("      --force                Also write when MBTL.exe is running, when the process list cannot");
Console.WriteLine("                             be read, or when the keystream looks");
Console.WriteLine("                             unreliable (not recommended).");
            Console.WriteLine();
            Console.WriteLine("  info <save> [--table <csv>]      Show version, keystream confidence and per character progress.");
            Console.WriteLine("  patch <save> <off> <value>       Write one field. Options: --bytes 1|2|4|8, --be, --dry-run,");
            Console.WriteLine("                                   --no-backup, --backup-dir <dir>, --force.");
            Console.WriteLine("  backup <save> [--dir <dir>] [--dry-run]     Copy the save into the backup folder now.");
            Console.WriteLine("  backups <save> [--dir <dir>]     List the backups of this save.");
            Console.WriteLine("  restore <save> [--file <bak>] [--dry-run]   Put a backup back (default: the most recent one).");
Console.WriteLine("      --include-safety       Also consider the copies taken before a restore as candidates.");
            Console.WriteLine("  derive <save> [--period 512] [--out key.bin]");
            Console.WriteLine("                                   Recover the repeating keystream.");
            Console.WriteLine("  decrypt <save> <key> <out>       Apply a keystream to a file (XOR is symmetric).");
            Console.WriteLine("  dump <save> <off> <len>          Hex dump of the decrypted save.");
            Console.WriteLine("  diff <saveA> <saveB> [--max-gap 3]");
            Console.WriteLine("                                   Compare two decrypted saves.");
            Console.WriteLine("  selftest [--keep]                Offline test of the whole pipeline (used by CI).");
            Console.WriteLine();
            Console.WriteLine("NOTES");
            Console.WriteLine("  * Close the game first: it rewrites the save on exit.");
            Console.WriteLine("  * Turn off Steam Cloud for this game while testing, or the cloud copy may win.");
            Console.WriteLine("  * Every write creates a timestamped backup outside the game folder.");
Console.WriteLine("  * --dry-run is accepted by every command that could write, and writes nothing.");
Console.WriteLine("  * Unknown options are an error (they used to be ignored silently).");
            Console.WriteLine("  * Single player / offline use only.");
        }
    }
}

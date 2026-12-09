/* ====================================================================
   Copyright 2026 Marc Tolkmitt

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
==================================================================== */

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Diagnostics.Runtime;
using Microsoft.Win32;

namespace WindowsHelloDemo
{
    /// <summary>
    /// What one look into a dump found.
    /// </summary>
    public sealed record DumpReport( bool Written, long Size, bool Deleted, int CdbThreads,
        string[ ] CdbLines, string[ ] ManagedLines, string Text, uint WriterThread, bool ClrMDSeesWriter )
    {
        /// <summary>which cdb ran, with its file version ( "WinDbg 10.0.29708.1000", "Windows SDK 10.0.26100.7705" ); empty if none</summary>
        public string CdbName { get; init; } = "";

        /// <summary>true if cdb was allowed to ask the symbol server of Microsoft</summary>
        public bool SymbolServer { get; init; }

        /// <summary>how long cdb ran</summary>
        public TimeSpan CdbTime { get; init; }

        /// <summary>files and bytes in the symbol cache before the look</summary>
        public ( int files, long bytes ) CacheBefore { get; init; }

        /// <summary>files and bytes in the symbol cache after the look</summary>
        public ( int files, long bytes ) CacheAfter { get; init; }

        /// <summary>the hosts that cdb named in its output ( only with the symbol server )</summary>
        public string[ ] Hosts { get; init; } = Array.Empty<string>( );

        /// <summary>true if cdb was started ( false: not found, signature not valid, no dump )</summary>
        public bool CdbRan { get; init; }

        /// <summary>requests for symbol files that found one, in the cache or loaded ( SYMSRV RESULT 0x00000000; only with the symbol server )</summary>
        public int SymbolsFound { get; init; }

        /// <summary>requests for symbol files that the server does not have ( SYMSRV RESULT 0x80190194, HTTP 404 )</summary>
        public int SymbolsMissing { get; init; }

        /// <summary>true if cdb reached the time limit and was stopped</summary>
        public bool CdbStopped { get; init; }

        /// <summary>false if the requests could not be counted ( cdb was stopped and its output could not be read )</summary>
        public bool SymbolsCounted { get; init; } = true;

        /// <summary>codes of the requests that failed otherwise ( network, refused ); cdb goes on without these files</summary>
        public string[ ] SymbolErrors { get; init; } = Array.Empty<string>( );

    }   // end: DumpReport

    /// <summary>
    /// Writes a dump of this program only, lets cdb from the Windows SDK show the native stack and ClrMD the C# methods
    /// of every thread, and deletes the dump afterwards. A dump holds the memory of the program, therefore it stays in
    /// %LOCALAPPDATA% and lives only for this look.
    /// The dump is written from a snapshot of the process ( PssCaptureSnapshot, then MiniDumpWriteDump ): written from
    /// the running process itself it failed once with ERROR_PARTIAL_COPY and showed unreliable stacks ( 02.12.26 ).
    /// Only installed release distributions, nothing from the internet ( decision 02.12.26, after Avira blocked a storage
    /// address that the symbol server redirected to as malware ): cdb takes the program files from System32 and the .NET
    /// folder ( -i ), symbols only from the folder of this program ( -y ), and ignores the symbol path variables ( -sins ); ClrMD uses the DAC of the installed
    /// runtime. cdb runs only from the folder of the Windows SDK, with fixed commands, and only after its signature was found valid.
    /// A dump that an earlier run left behind ( the program ended during the look ) is removed at the start of the next run.
    /// Since 0.2.1 ( R12b ): cdb of the WinDbg package of this user first ( newer, it names C# methods without any symbol
    /// file, measured 08.12.26 ), otherwise the one of the Windows SDK; both only with a valid signature. The symbol server of
    /// Microsoft only on request ( Run with symbolServer ): the symbol files ( PDB ) are not signed, they are trusted only
    /// through the TLS connection and the GUID and age that the signed program file names; they stay in SymbolCache until
    /// DeleteSymbolCache. Without the request nothing goes to the internet, as before.
    /// Since 0.2.2 ( R12c ): with the symbol server cdb starts with -n ( noisy from the start: the files it loads while it
    /// opens the dump are counted too ); the report counts the results of the symbol server ( found, not on the server,
    /// failed with code ) and says that the server redirects to storage of Microsoft that cdb does not name. CacheState
    /// never throws ( a locked or vanishing cache gives 0, 0 and a note ), so Run never throws again. "cdb ran" only if cdb ran.
    /// Since 0.3.0 ( R12d ): stopped at the time limit, the requests are still counted from the output up to the stop, and the
    /// display says so ( before: "0 found" after files were loaded ); DeleteSymbolCache says when it cannot count the files
    /// ( before: "0 files left" for a cache it could not read ); the display counts "symbol requests", not files.
    /// Since 0.3.1 ( R12e ): a failed reading of the output of cdb no longer throws ( OutputAfterStop; before, after a stop
    /// the display said "cdb did not run" ), a failed error output alone no longer stops the counting; "cdb ran ... s" is
    /// measured from the start of cdb to its end or stop ( before: with the signature check and the wait for the output ).
    /// No user interface, no message boxes.
    /// created on: 02.12.26
    /// last edit: 09.12.26
    /// </summary>
    public static class DumpCheck
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.3.1";

        /// <summary>package family of WinDbg ( MSIX of Microsoft )</summary>
        public const string WinDbgFamily = "Microsoft.WinDbg_8wekyb3d8bbwe";

        /// <summary>the symbol server of Microsoft, asked only with Run( limit, true )</summary>
        public const string SymbolServerUrl = "https://msdl.microsoft.com/download/symbols";

        /// <summary>folder of the symbol cache; it stays between runs, DeleteSymbolCache removes it</summary>
        public static string SymbolCache => Path.Combine( Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData ), "Windows-Hello-Demo", "symbols" );

        /// <summary>folder of the dumps</summary>
        public static string DumpFolder => Path.Combine( Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData ), "Windows-Hello-Demo", "dumps" );

        // MiniDumpWithDataSegs | WithFullMemory | WithHandleData | WithUnloadedModules | WithFullMemoryInfo
        // | WithThreadInfo | WithTokenInformation: the whole memory, the stacks can be unwound
        const uint fullDump = 0x1 | 0x2 | 0x4 | 0x20 | 0x800 | 0x1000 | 0x40000;

        /// <summary>
        /// Path of the cdb.exe that is used ( CdbChoice of CdbCandidates ), null if neither WinDbg nor the debugging tools of
        /// the Windows SDK are installed.
        /// </summary>
        public static string? CdbPath( )
        {
            return ( CdbChoice( CdbCandidates( ) )?.path );

        }   // end: string CdbPath

        /// <summary>
        /// The places of cdb.exe in the order they are tried: first the one in the WinDbg package of this user, then the one
        /// of the Windows SDK. A place in the list may not exist; a missing package or SDK is simply not in the list.
        /// </summary>
        public static List<( string name, string path )> CdbCandidates( )
        {
            List<( string name, string path )> candidates = new List<( string, string )>( );
            bool arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
            string? winDbg = WinDbgFolder( );
            if ( winDbg != null )
                candidates.Add( ( "WinDbg", Path.Combine( winDbg, arm ? "arm64" : "amd64", "cdb.exe" ) ) );
            using RegistryKey baseKey = RegistryKey.OpenBaseKey( RegistryHive.LocalMachine, RegistryView.Registry32 );
            using RegistryKey? roots = baseKey.OpenSubKey( @"SOFTWARE\Microsoft\Windows Kits\Installed Roots" );
            if ( roots?.GetValue( "KitsRoot10" ) is string kitsRoot )
                candidates.Add( ( "Windows SDK", Path.Combine( kitsRoot, "Debuggers", arm ? "arm64" : "x64", "cdb.exe" ) ) );
            return ( candidates );

        }   // end: List CdbCandidates

        /// <summary>
        /// the first candidate whose file exists, null if none
        /// </summary>
        public static ( string name, string path )? CdbChoice( IEnumerable<( string name, string path )> candidates )
        {
            foreach ( ( string name, string path ) candidate in candidates )
                if ( File.Exists( candidate.path ) )
                    return ( candidate );
            return ( null );

        }   // end: CdbChoice

        /// <summary>
        /// install folder of the WinDbg package of this user, null if it is not installed or cannot be asked
        /// </summary>
        static string? WinDbgFolder( )
        {
            try
            {
                Windows.Management.Deployment.PackageManager manager = new Windows.Management.Deployment.PackageManager( );
                foreach ( Windows.ApplicationModel.Package package in manager.FindPackagesForUser( string.Empty, WinDbgFamily ) )
                    return ( package.InstalledPath );   // one package per family and user
                return ( null );
            }
            catch ( Exception )
            {   // no package service: as if WinDbg were not installed
                return ( null );
            }   // end: no package service

        }   // end: string WinDbgFolder

        /// <summary>
        /// files and bytes in the symbol cache ( 0, 0 if there is none or it cannot be read ). Never throws.
        /// </summary>
        public static ( int files, long bytes ) CacheState( )
        {
            return ( CacheState( out _ ) );

        }   // end: CacheState

        /// <summary>
        /// files and bytes in the symbol cache ( 0, 0 if there is none ). Never throws: if the cache cannot be read ( a folder
        /// without access, a folder that vanishes while it is counted ), 0, 0 and the reason in problem.
        /// </summary>
        /// <param name="problem">null, or why the cache could not be counted</param>
        public static ( int files, long bytes ) CacheState( out string? problem )
        {
            problem = null;
            try
            {
                if ( !Directory.Exists( SymbolCache ) )
                    return ( 0, 0 );
                FileInfo[ ] files = new DirectoryInfo( SymbolCache ).GetFiles( "*", SearchOption.AllDirectories );
                return ( files.Length, files.Sum( file => file.Length ) );
            }
            catch ( Exception error ) when ( error is IOException || error is UnauthorizedAccessException )
            {   // cannot be counted: say it, do not throw
                problem = "symbol cache not counted: " + error.Message;
                return ( 0, 0 );
            }   // end: cannot be counted

        }   // end: CacheState

        /// <summary>
        /// Removes the symbol cache with everything in it. Never throws. If the cache cannot be read before or after, the files
        /// are not counted ( counted false, files and bytes 0 ) and the note says why.
        /// </summary>
        /// <returns>files and bytes removed, whether they could be counted, and a note</returns>
        public static ( int files, long bytes, bool counted, string note ) DeleteSymbolCache( )
        {
            ( int files, long bytes ) before = CacheState( out string? beforeProblem );
            try
            {
                if ( Directory.Exists( SymbolCache ) )
                    Directory.Delete( SymbolCache, true );
                string state = Directory.Exists( SymbolCache ) ? "the folder is still there" : "no cache left";
                if ( beforeProblem != null )
                    return ( 0, 0, false, $"{state}, the files before were not counted ( {beforeProblem} )" );
                return ( before.files, before.bytes, true, state );
            }
            catch ( Exception error ) when ( error is IOException || error is UnauthorizedAccessException )
            {   // e.g. a file in use: say what is left
                ( int files, long bytes ) left = CacheState( out string? leftProblem );
                if ( beforeProblem != null || leftProblem != null )
                    return ( 0, 0, false, $"files left cannot be counted ( {leftProblem ?? beforeProblem} ): {error.Message}" );
                return ( before.files - left.files, before.bytes - left.bytes, true, $"{left.files} files left: {error.Message}" );
            }   // end: e.g. a file in use

        }   // end: DeleteSymbolCache

        /// <summary>
        /// Writes the dump, looks into it with cdb and ClrMD, deletes it. Never throws.
        /// </summary>
        /// <param name="cdbLimit">time limit for cdb</param>
        /// <param name="symbolServer">true: cdb may load symbol files from the symbol server of Microsoft into SymbolCache</param>
        public static DumpReport Run( TimeSpan cdbLimit, bool symbolServer = false )
        {
            string cdbName = "";
            string[ ] hosts = Array.Empty<string>( );
            bool cdbRan = false;
            bool cdbStopped = false;
            bool symbolsCounted = true;
            ( int found, int missing, string[ ] errors ) symbols = ( 0, 0, Array.Empty<string>( ) );
            List<string> notes = new List<string>( );
            ( int files, long bytes ) cacheBefore = CacheState( out string? cacheProblem );
            if ( cacheProblem != null )
                notes.Add( cacheProblem + " ( before )" );
            Stopwatch cdbTime = new Stopwatch( );
            string dump = Path.Combine( DumpFolder, $"dump-{DateTime.Now:yyyyMMdd-HHmmss-fff}.dmp" );
            bool written = false;
            long size = 0;
            int cdbThreads = 0;
            uint writer = GetCurrentThreadId( );
            bool clrSeesWriter = false;
            string[ ] cdbLines = Array.Empty<string>( );
            string[ ] managedLines = Array.Empty<string>( );
            try
            {
                Directory.CreateDirectory( DumpFolder );
                int removed = 0;
                foreach ( string old in Directory.GetFiles( DumpFolder, "dump-*.dmp" ) )
                {   // left behind by an earlier run that did not end ( crash, closed by force )
                    try
                    {
                        File.Delete( old );
                        removed++;
                    }
                    catch ( Exception oldError ) when ( oldError is IOException || oldError is UnauthorizedAccessException )
                    {   // in use, e.g. by a second demo: it stays
                        notes.Add( "old dump stays: " + Path.GetFileName( old ) );
                    }   // end: in use, e.g. by a second demo
                }   // end: left behind by an earlier run
                if ( removed > 0 )
                    notes.Add( $"{removed} old dump{( removed == 1 ? "" : "s" )} of an earlier run removed" );
                string? error = WriteDump( dump );
                if ( error != null )
                    notes.Add( "dump not written: " + error );
                else
                {   // look into it
                    written = true;
                    size = new FileInfo( dump ).Length;
                    ( cdbThreads, cdbLines, string cdbNote, cdbName, hosts, cdbRan, symbols, cdbStopped, symbolsCounted ) = LookWithCdb( dump, cdbLimit, writer, symbolServer, cdbTime );
                    notes.Add( "cdb: " + cdbNote );
                    ( managedLines, clrSeesWriter, string clrNote ) = LookWithClrMD( dump, writer );
                    notes.Add( "ClrMD: " + clrNote );
                }   // end: look into it
            }
            catch ( Exception error )
            {   // the demo goes on
                notes.Add( "error: " + error.Message );
            }   // end: the demo goes on
            finally
            {
                try
                {
                    if ( File.Exists( dump ) )
                        File.Delete( dump );
                }
                catch ( Exception error )
                {   // say it, never hide a dump that is left behind
                    notes.Add( "could not delete the dump: " + error.Message );
                }   // end: say it, never hide a dump that is left behind
            }
            // only now: after the finally above
            bool deleted = !File.Exists( dump );
            ( int files, long bytes ) cacheAfter = CacheState( out cacheProblem );
            if ( cacheProblem != null )
                notes.Add( cacheProblem + " ( after )" );
            return ( new DumpReport( written, size, deleted, cdbThreads, cdbLines, managedLines, string.Join( "; ", notes ),
                writer, clrSeesWriter )
            {
                CdbName = cdbName,
                SymbolServer = symbolServer,
                CdbTime = cdbTime.Elapsed,
                CacheBefore = cacheBefore,
                CacheAfter = cacheAfter,
                Hosts = hosts,
                CdbRan = cdbRan,
                SymbolsFound = symbols.found,
                SymbolsMissing = symbols.missing,
                SymbolErrors = symbols.errors,
                CdbStopped = cdbStopped,
                SymbolsCounted = symbolsCounted
            } );

        }   // end: DumpReport Run

        /// <summary>
        /// The report as lines for the display.
        /// </summary>
        public static IEnumerable<string> Describe( DumpReport report )
        {
            yield return ( report.Written
                ? $"Dump of this program: {report.Size / 1024.0 / 1024.0:F1} MB written, deleted afterwards: {( report.Deleted ? "yes" : "NO" )}."
                : $"Dump of this program: {report.Text}, deleted afterwards: {( report.Deleted ? "yes" : "NO" )}." );
            if ( !report.Written )
                yield break;
            yield return ( report.Text + "." );
            if ( !report.CdbRan )
                yield return ( "cdb did not run ( see above ): nothing was asked from the symbol server or the internet." );
            else if ( report.SymbolServer )
                yield return ( $"Symbol server {SymbolServerUrl}: cdb ran {report.CdbTime.TotalSeconds:F1} s"
                    + ( report.CdbStopped ? " and was stopped at the time limit" : "" ) + $"; cache {SymbolCache}: "
                    + $"{report.CacheBefore.files} files ( {report.CacheBefore.bytes / 1024.0 / 1024.0:F1} MB ) before, "
                    + $"{report.CacheAfter.files} files ( {report.CacheAfter.bytes / 1024.0 / 1024.0:F1} MB ) after, it stays; "
                    + ( !report.SymbolsCounted ? "symbol requests: not counted, cdb was stopped and its output could not be read; "
                        : ( report.CdbStopped ? "symbol requests until the stop: " : "symbol requests: " )
                        + $"{report.SymbolsFound} found, {report.SymbolsMissing} not on the server, "
                        + ( report.SymbolErrors.Length == 0 ? "0 failed; "
                            : $"{report.SymbolErrors.Length} failed ( {string.Join( ", ", report.SymbolErrors )} ), cdb went on without them; " ) )
                    + $"hosts named by cdb: {( report.Hosts.Length > 0 ? string.Join( ", ", report.Hosts ) : "none" )}, "
                    + "the server redirects the downloads to storage of Microsoft ( Azure ) that cdb does not name. "
                    + "The symbol files are not signed: they are trusted only through the TLS connection and the GUID and age that the signed program file names." );
            else
                yield return ( $"cdb ran {report.CdbTime.TotalSeconds:F1} s without the symbol server: only installed files, nothing from the internet." );
            yield return ( $"cdb, native stack of the thread that wrote the dump ( OS thread 0x{report.WriterThread:X}, {report.CdbThreads} threads in the dump ):" );
            foreach ( string line in report.CdbLines )
                yield return ( "    " + line );
            yield return ( $"ClrMD, C# methods per thread ( finds the writing thread with DumpCheck.WriteDump: {( report.ClrMDSeesWriter ? "yes" : "no" )} ):" );
            foreach ( string line in report.ManagedLines )
                yield return ( "    " + line );

        }   // end: IEnumerable<string> Describe

        // PssCaptureSnapshot: clone of the memory, handles, threads with their context
        const uint snapshotFlags = 0x1 | 0x4 | 0x8 | 0x10 | 0x20 | 0x40 | 0x80 | 0x100 | 0x200
            | 0x04000000 | 0x08000000 | 0x20000000 | 0x80000000;
        const uint contextAll = 0x10001F;   // CONTEXT_ALL ( x64 )
        const int isProcessSnapshotCallback = 16;
        const int S_FALSE = 1;

        // kept alive while MiniDumpWriteDump runs
        static readonly MiniDumpCallback snapshotCallback = SnapshotCallback;

        /// <summary>
        /// writes the dump of this process from a snapshot
        /// </summary>
        /// <returns>null on success, otherwise the reason</returns>
        static string? WriteDump( string dump )
        {
            using Process self = Process.GetCurrentProcess( );
            int result = PssCaptureSnapshot( self.Handle, snapshotFlags, contextAll, out IntPtr snapshot );
            if ( result != 0 )
                return ( $"PssCaptureSnapshot failed, error {result}" );
            try
            {
                using FileStream file = new FileStream( dump, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None );
                MINIDUMP_CALLBACK_INFORMATION callback = new MINIDUMP_CALLBACK_INFORMATION
                {
                    CallbackRoutine = Marshal.GetFunctionPointerForDelegate( snapshotCallback )
                };
                if ( MiniDumpWriteDump( snapshot, ( uint ) self.Id, file.SafeFileHandle, fullDump,
                    IntPtr.Zero, IntPtr.Zero, ref callback ) )
                    return ( null );
                return ( $"MiniDumpWriteDump failed, error 0x{Marshal.GetLastPInvokeError( ):X8}" );
            }
            finally
            {
                PssFreeSnapshot( GetCurrentProcess( ), snapshot );
            }

        }   // end: string WriteDump

        /// <summary>
        /// tells MiniDumpWriteDump that the handle is a snapshot ( IsProcessSnapshotCallback: S_FALSE )
        /// </summary>
        static bool SnapshotCallback( IntPtr param, IntPtr input, IntPtr output )
        {
            // MINIDUMP_CALLBACK_INPUT ( packed to 4 bytes in dbghelp.h ): ULONG ProcessId, HANDLE ProcessHandle, ULONG CallbackType
            int type = Marshal.ReadInt32( input, 4 + IntPtr.Size );
            if ( type == isProcessSnapshotCallback )
                Marshal.WriteInt32( output, S_FALSE );   // MINIDUMP_CALLBACK_OUTPUT.Status
            return ( true );

        }   // end: bool SnapshotCallback

        /// <summary>
        /// cdb with fixed commands: stacks of all threads ( "~*k" ), then quit. Keeps the stack of the thread
        /// that called MiniDumpWriteDump. With symbolServer also -n and "!sym noisy" first, so that the output names the hosts
        /// and the result of every request to the symbol server, also of those while the dump is opened.
        /// time runs only from the start of cdb to its end or stop ( since 0.3.1 ).
        /// </summary>
        static ( int threads, string[ ] lines, string note, string name, string[ ] hosts, bool ran,
            ( int found, int missing, string[ ] errors ) symbols, bool stopped, bool counted ) LookWithCdb( string dump, TimeSpan limit, uint writer, bool symbolServer, Stopwatch time )
        {
            ( int, int, string[ ] ) noSymbols = ( 0, 0, Array.Empty<string>( ) );
            ( string name, string path )? choice = CdbChoice( CdbCandidates( ) );
            if ( choice == null )
                return ( 0, Array.Empty<string>( ), "not found: neither WinDbg nor the debugging tools of the Windows SDK", "", Array.Empty<string>( ), false, noSymbols, false, true );
            string cdb = choice.Value.path;
            FileVersionInfo file = FileVersionInfo.GetVersionInfo( cdb );
            string name = $"{choice.Value.name} {file.FileMajorPart}.{file.FileMinorPart}.{file.FileBuildPart}.{file.FilePrivatePart}";
            SignatureResult own = SignatureCheck.Check( cdb );
            if ( !own.Valid )
                return ( 0, Array.Empty<string>( ), $"{name} not started, its own signature is not valid: " + own.Text, name, Array.Empty<string>( ), false, noSymbols, false, true );

            // program files only from installed folders, symbols from the folder of this program and, on request, the symbol server
            string images = string.Join( ";", Environment.SystemDirectory,
                RuntimeEnvironment.GetRuntimeDirectory( ), AppContext.BaseDirectory );
            string symbols = AppContext.BaseDirectory;
            if ( symbolServer )
            {   // cache of this program, kept
                Directory.CreateDirectory( SymbolCache );
                symbols += $";srv*{SymbolCache}*{SymbolServerUrl}";
            }   // end: cache of this program, kept
            ProcessStartInfo start = new ProcessStartInfo( cdb )
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            if ( symbolServer )
                start.ArgumentList.Add( "-n" );   // noisy from the start, measured 08.12.26: "!sym noisy" comes after the first loads
            foreach ( string argument in new[ ] { "-sins", "-z", dump,
                "-y", symbols,
                "-i", images,
                "-c", symbolServer ? "!sym noisy; ~*k 40; q" : "~*k 40; q" } )
                start.ArgumentList.Add( argument );
            time.Start( );
            using Process process = Process.Start( start ) ?? throw new InvalidOperationException( "cdb did not start" );
            process.StandardInput.Close( );
            Task<string> output = process.StandardOutput.ReadToEndAsync( );
            Task<string> errors = process.StandardError.ReadToEndAsync( );
            if ( !process.WaitForExit( ( int ) limit.TotalMilliseconds ) )
            {   // hangs: stop it, but count what cdb asked the symbol server up to here ( R12d, C1 )
                process.Kill( true );
                time.Stop( );
                string shown = limit.TotalSeconds < 1 ? $"{limit.TotalMilliseconds:F0} ms" : $"{limit.TotalSeconds:F0} s";
                string stoppedNote = $"{name}, time limit of {shown} reached, stopped";
                if ( !symbolServer )
                    return ( 0, Array.Empty<string>( ), stoppedNote, name, Array.Empty<string>( ), true, noSymbols, true, true );
                // the pipes close with the process; wait a little for the rest of the output
                string? rest = OutputAfterStop( output, errors, 5000 );
                if ( rest == null )
                    return ( 0, Array.Empty<string>( ), stoppedNote + ", its output could not be read", name, Array.Empty<string>( ), true, noSymbols, true, false );
                return ( 0, Array.Empty<string>( ), stoppedNote, name, Hosts( rest ), true, SymbolResults( rest ), true, true );
            }   // end: hangs: stop it
            time.Stop( );
            string? text = OutputAfterStop( output, errors, 5000 );
            if ( text == null )
                return ( 0, Array.Empty<string>( ), name + " ran, its output could not be read", name, Array.Empty<string>( ), true, noSymbols, false, !symbolServer );
            string[ ] hosts = symbolServer ? Hosts( text ) : Array.Empty<string>( );
            ( int found, int missing, string[ ] errors ) symbolResults = symbolServer ? SymbolResults( text ) : noSymbols;

            // split into threads: a thread starts with a line like "   3  Id: 1a2c.3b4 Suspend: ...", 3b4 = OS thread
            List<( uint id, List<string> frames )> threads = new List<( uint, List<string> )>( );
            foreach ( string raw in text.Split( '\n' ) )
            {   // every line of the output
                string line = raw.TrimEnd( );
                int at = line.IndexOf( " Id: ", StringComparison.Ordinal );
                if ( at >= 0 && line.Contains( "Suspend:" ) )
                {   // new thread
                    string ids = line.Substring( at + 5 ).Split( ' ' )[ 0 ];
                    string tid = ids.Contains( '.' ) ? ids.Substring( ids.IndexOf( '.' ) + 1 ) : "";
                    threads.Add( ( uint.TryParse( tid, System.Globalization.NumberStyles.HexNumber, null, out uint id ) ? id : 0, new List<string>( ) ) );
                }   // end: new thread
                else if ( threads.Count > 0 && line.Contains( '!' ) )
                    threads[ ^1 ].frames.Add( line );
            }   // end: every line of the output
            List<string>? frames = threads.FirstOrDefault( t => t.id == writer ).frames;
            string[ ] lines = ( frames ?? new List<string>( ) )
                .Select( l => FrameOnly( l ) )
                .Take( 12 )
                .ToArray( );
            string note = frames != null
                ? $"{name}, exit code {process.ExitCode}, {threads.Count} threads"
                : $"{name}, exit code {process.ExitCode}, {threads.Count} threads, the writing thread was not found";
            return ( threads.Count, lines, note, name, hosts, true, symbolResults, false, true );

        }   // end: LookWithCdb

        /// <summary>
        /// The output of cdb once both readers have ended, at most ms milliseconds of waiting; null when the output was not
        /// read to its end ( still reading, failed or canceled ). A failed reading of the error output alone does not count.
        /// Never throws ( since 0.3.1, R12e: Task.WaitAll throws when a reader failed, and the display said "cdb did not run" ).
        /// </summary>
        public static string? OutputAfterStop( Task<string> output, Task errors, int ms )
        {
            try
            {
                Task.WaitAll( new Task[ ] { output, errors }, ms );
            }
            catch ( AggregateException )
            {   // a reader failed: decided below by the state of the output
            }   // end: a reader failed
            return ( output.Status == TaskStatus.RanToCompletion ? output.Result : null );

        }   // end: string? OutputAfterStop

        /// <summary>
        /// the hosts named in the output of cdb, each once, sorted
        /// </summary>
        static string[ ] Hosts( string output )
        {
            return ( Regex.Matches( output, @"https?://([A-Za-z0-9.\-]+)" ).Select( m => m.Groups[ 1 ].Value.ToLowerInvariant( ) )
                .Distinct( ).OrderBy( h => h, StringComparer.Ordinal ).ToArray( ) );

        }   // end: string[] Hosts

        /// <summary>
        /// Counts the results of the symbol server in the noisy output of cdb: every request ends with a line
        /// "SYMSRV:  RESULT: 0x........" ( measured 08.12.26 with WinDbg 10.0.29708.1000 ): 0x00000000 found ( cache or
        /// download ), 0x80190194 not on the server ( HTTP 404 ), every other code failed.
        /// </summary>
        /// <returns>found, not on the server, the codes of the failed requests in their order</returns>
        public static ( int found, int missing, string[ ] errors ) SymbolResults( string output )
        {
            int found = 0;
            int missing = 0;
            List<string> errors = new List<string>( );
            foreach ( Match result in Regex.Matches( output, @"^SYMSRV:\s+RESULT:\s+0x([0-9A-Fa-f]{8})\s*$", RegexOptions.Multiline ) )
            {   // one request
                string code = result.Groups[ 1 ].Value.ToUpperInvariant( );
                if ( code == "00000000" )
                    found++;
                else if ( code == "80190194" )
                    missing++;
                else
                    errors.Add( "0x" + code );
            }   // end: one request
            return ( found, missing, errors.ToArray( ) );

        }   // end: SymbolResults

        /// <summary>
        /// the frame of a cdb stack line without the two addresses in front ( "Child-SP RetAddr Call Site" ):
        /// the column with module!function
        /// </summary>
        static string FrameOnly( string line )
        {
            string[ ] parts = line.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
            return ( parts.LastOrDefault( part => part.Contains( '!' ) ) ?? line.Trim( ) );

        }   // end: string FrameOnly

        /// <summary>
        /// ClrMD: the C# methods of every thread that has some, at most 8 per thread
        /// </summary>
        static ( string[ ] lines, bool seesWriter, string note ) LookWithClrMD( string dump, uint writer )
        {
            using DataTarget target = DataTarget.LoadDump( dump );
            ClrInfo? info = target.ClrVersions.FirstOrDefault( );
            if ( info == null )
                return ( Array.Empty<string>( ), false, "no .NET runtime found in the dump" );
            using ClrRuntime runtime = info.CreateRuntime( );
            List<string> lines = new List<string>( );
            int withMethods = 0;
            bool seesWriter = false;
            foreach ( ClrThread thread in runtime.Threads )
            {   // every thread of the runtime
                if ( !thread.IsAlive )
                    continue;
                string[ ] methods = thread.EnumerateStackTrace( )
                    .Where( frame => frame.Method != null )
                    .Select( frame => frame.Method!.Signature ?? "?" )
                    .Take( 8 )
                    .ToArray( );
                if ( methods.Length == 0 )
                    continue;
                withMethods++;
                bool isWriter = thread.OSThreadId == writer;
                if ( isWriter && methods.Any( m => m.Contains( "DumpCheck.WriteDump" ) ) )
                    seesWriter = true;
                lines.Add( $"thread {thread.ManagedThreadId} ( OS 0x{thread.OSThreadId:X} ){( isWriter ? ", wrote the dump" : "" )}:" );
                lines.AddRange( methods.Select( m => "    " + m ) );
            }   // end: every thread of the runtime
            return ( lines.ToArray( ), seesWriter, $".NET {info.Version}, {withMethods} threads with C# methods" );

        }   // end: LookWithClrMD

        // ---------------------------------------------     native declarations

        [StructLayout( LayoutKind.Sequential, Pack = 4 )]
        struct MINIDUMP_CALLBACK_INFORMATION
        {
            public IntPtr CallbackRoutine;
            public IntPtr CallbackParam;
        }   // end: MINIDUMP_CALLBACK_INFORMATION

        [UnmanagedFunctionPointer( CallingConvention.Winapi )]
        [return: MarshalAs( UnmanagedType.Bool )]
        delegate bool MiniDumpCallback( IntPtr param, IntPtr input, IntPtr output );

        [DllImport( "dbghelp.dll", SetLastError = true )]
        [return: MarshalAs( UnmanagedType.Bool )]
        static extern bool MiniDumpWriteDump( IntPtr process, uint processId, Microsoft.Win32.SafeHandles.SafeFileHandle file,
            uint dumpType, IntPtr exceptionParam, IntPtr userStreamParam, ref MINIDUMP_CALLBACK_INFORMATION callbackParam );

        [DllImport( "kernel32.dll" )]
        static extern int PssCaptureSnapshot( IntPtr process, uint captureFlags, uint threadContextFlags, out IntPtr snapshot );

        [DllImport( "kernel32.dll" )]
        static extern int PssFreeSnapshot( IntPtr process, IntPtr snapshot );

        [DllImport( "kernel32.dll" )]
        static extern IntPtr GetCurrentProcess( );

        [DllImport( "kernel32.dll" )]
        static extern uint GetCurrentThreadId( );

    }   // end: DumpCheck
}   // end: namespace WindowsHelloDemo

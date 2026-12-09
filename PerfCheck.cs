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

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace WindowsHelloDemo
{
    /// <summary>
    /// result of chapter 5: recorded or the reason, the events of the demo as read back, the notes of WprHelper, the time,
    /// the answer of the work that was measured
    /// </summary>
    public sealed record PerfReport( bool Recorded, string? Problem, IReadOnlyList<PerfRow> Rows, IReadOnlyList<string> Notes,
        long Milliseconds, string WorkText );

    /// <summary>
    /// Chapter 5, the part without rights: the demo makes a pipe that only this user and Administrators may open, starts
    /// WprHelper through UAC with the id of the pipe, checks that the other end of the pipe is that process, sends its own
    /// events around a small real work while the recording runs, then "stop", and shows what comes back.
    /// Time limits: 120 s until WprHelper is connected ( the question of UAC is open during that time ), then 120 s for the rest.
    /// Since 0.1.1 ( R14 ): before Windows is asked, WprHelper.exe must be one single file without loose files next to it, and
    /// its signature must be valid or absent ( CheckHelper ).
    /// No user interface, no message boxes; the finger is asked before, by the window.
    /// created on: 09.12.26
    /// last edit: 09.12.26
    /// </summary>
    public static class PerfCheck
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1.1";

        const int ERROR_CANCELLED = 1223;   // UAC: the user said no

        /// <summary>WprHelper next to the program</summary>
        public static string HelperPath => Path.Combine( AppContext.BaseDirectory, "WprHelper.exe" );

        /// <summary>
        /// Records the events of the demo around work ( WprHelper with administrator rights, Windows asks ). Never throws.
        /// </summary>
        /// <param name="work">the small work that is measured; its answer is shown</param>
        /// <param name="token">closing the window</param>
        public static Task<PerfReport> Run( Func<Task<string>> work, CancellationToken token )
        {
            return ( Run( work, HelperPath, true, true, TimeSpan.FromSeconds( 120 ), token ) );

        }   // end: Task<PerfReport> Run

        /// <summary>
        /// as above; for the tests: another helper, without UAC ( the test runs with administrator rights already ), without
        /// "stop", other time limit
        /// </summary>
        internal static async Task<PerfReport> Run( Func<Task<string>> work, string helper, bool elevate, bool sendStop,
            TimeSpan limit, CancellationToken token )
        {
            Stopwatch watch = Stopwatch.StartNew( );
            List<string> notes = new List<string>( );
            List<PerfRow> rows = new List<PerfRow>( );
            string workText = "";
            PerfReport Report( string? problem ) => new PerfReport( problem == null, problem, rows, notes, watch.ElapsedMilliseconds, workText );

            try
            {
                if ( !File.Exists( helper ) )
                    return ( Report( $"not started: {Path.GetFileName( helper )} is missing next to the program ( {Path.GetDirectoryName( helper )} )" ) );
                string? refused = CheckHelper( helper, notes );
                if ( refused != null )
                    return ( Report( refused ) );
                Guid id = Guid.NewGuid( );
                using NamedPipeServerStream pipe = NamedPipeServerStreamAcl.Create( PerfShared.PipeName( id ), PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, PipeRules( ) );

                ProcessStartInfo start = new ProcessStartInfo( helper, id.ToString( "N" ) )
                {
                    UseShellExecute = elevate,
                    CreateNoWindow = true
                };
                if ( elevate )
                {   // Windows asks ( UAC )
                    start.Verb = "runas";
                    start.WindowStyle = ProcessWindowStyle.Hidden;
                }   // end: Windows asks
                Process? process;
                try
                {
                    process = Process.Start( start );
                }
                catch ( Win32Exception error ) when ( error.NativeErrorCode == ERROR_CANCELLED )
                {   // no at the question of Windows
                    return ( Report( "not recorded: the administrator rights were not given ( Windows asked, the answer was no )" ) );
                }   // end: no at the question of Windows
                if ( process == null )
                    return ( Report( "not recorded: WprHelper did not start" ) );
                using ( process )
                {
                    using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource( token );
                    waiting.CancelAfter( limit );
                    try
                    {
                        await pipe.WaitForConnectionAsync( waiting.Token );
                    }
                    catch ( OperationCanceledException )
                    {   // closed or too long
                        return ( Report( token.IsCancellationRequested ? "stopped: the window is closing"
                            : $"not recorded: WprHelper did not answer within {limit.TotalSeconds:0} s" ) );
                    }   // end: closed or too long
                    if ( !GetNamedPipeClientProcessId( pipe.SafePipeHandle, out uint client ) || client != ( uint ) process.Id )
                        return ( Report( $"not recorded: the pipe was opened by another process ( {client} ), not by WprHelper ( {process.Id} )" ) );

                    string? problem = await Talk( pipe, work, sendStop, notes, rows, text => workText = text, limit, token );
                    if ( !process.WaitForExit( 10000 ) )
                        notes.Add( $"WprHelper has not ended 10 s after its last line ( pid {process.Id} )" );
                    return ( Report( problem ) );
                }
            }
            catch ( Exception error )
            {   // the demo goes on
                return ( Report( "not recorded: " + error.Message ) );
            }   // end: the demo goes on

        }   // end: Task<PerfReport> Run

        /// <summary>
        /// Before Windows is asked ( R14 ): WprHelper is one single file, so loose files that would tell .NET what to load
        /// ( left over from an older build or put there ) are refused; its signature must be valid or absent. Signed but not
        /// valid ( changed, broken, not trusted, expired ) is refused. null = start it; the note names the signer.
        /// Limit: the file lies in a folder this user may change, between this check and the start it could still be swapped.
        /// </summary>
        static string? CheckHelper( string helper, List<string> notes )
        {
            string folder = Path.GetDirectoryName( helper ) ?? "";
            foreach ( string loose in new[ ] { "WprHelper.dll", "WprHelper.deps.json", "WprHelper.runtimeconfig.json", "WprHelper.runtimeconfig.dev.json" } )
                if ( File.Exists( Path.Combine( folder, loose ) ) )
                    return ( $"not started: {loose} lies next to WprHelper.exe; WprHelper is one single file, a loose file there is left over from an older build or was put there ( build again, or delete it ); Windows was not asked" );
            SignatureResult signature = SignatureCheck.Check( helper );
            if ( signature.Valid )
            {   // signed and valid
                notes.Add( $"WprHelper.exe is signed by {signature.Signer}, the signature is valid ( checked before Windows asked )" );
                return ( null );
            }   // end: signed and valid
            if ( signature.State == SignatureState.NotSigned )
            {   // as built from the repository
                notes.Add( "WprHelper.exe is not signed, so Windows names an unknown publisher" );
                return ( null );
            }   // end: as built from the repository
            return ( $"not started: the signature of WprHelper.exe is not valid ( {signature.State}: {signature.Text} ); Windows was not asked" );

        }   // end: string? CheckHelper

        /// <summary>
        /// the lines with WprHelper; null when it has recorded, else the reason
        /// </summary>
        static async Task<string?> Talk( NamedPipeServerStream pipe, Func<Task<string>> work, bool sendStop, List<string> notes,
            List<PerfRow> rows, Action<string> workDone, TimeSpan limit, CancellationToken token )
        {
            UTF8Encoding utf8 = new UTF8Encoding( false );
            using StreamReader reader = new StreamReader( pipe, utf8, false, 1024, true );
            using StreamWriter writer = new StreamWriter( pipe, utf8, 1024, true ) { AutoFlush = true };
            using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource( token );
            waiting.CancelAfter( limit );
            string? problem = null;
            bool ready = false;
            while ( true )
            {   // one line of WprHelper
                string? line;
                try
                {
                    line = await reader.ReadLineAsync( waiting.Token );
                }
                catch ( OperationCanceledException )
                {   // closed or too long
                    return ( token.IsCancellationRequested ? "stopped: the window is closing" : $"WprHelper did not end within {limit.TotalSeconds:0} s" );
                }   // end: closed or too long
                if ( line == null )
                    return ( problem ?? "WprHelper ended without its last line" );
                ( string word, string text ) = Split( line );
                if ( word == PerfShared.Ready && !ready )
                {   // the recording runs: the own events around the work
                    ready = true;
                    DemoEvents.Log.Step( 1, "the recording runs, the demo starts its work" );
                    string answer = await work( );
                    workDone( answer );
                    DemoEvents.Log.Step( 2, "work done: " + answer );
                    DemoEvents.Log.Step( 3, "the demo stops the recording" );
                    if ( sendStop )
                        await writer.WriteLineAsync( PerfShared.Stop );
                }   // end: the recording runs
                else if ( word == PerfShared.Row )
                {   // one event
                    PerfRow? row = PerfShared.ParseRow( line );
                    if ( row != null )
                        rows.Add( row );
                    else
                        notes.Add( "a line of WprHelper could not be read" );
                }   // end: one event
                else if ( word == PerfShared.Note )
                    notes.Add( text );
                else if ( word == PerfShared.Error )
                    problem = "not recorded: " + text;
                else if ( word == PerfShared.End )
                    return ( problem ?? ( ready ? null : "WprHelper ended before the recording ran" ) );
                else
                    notes.Add( "unknown line of WprHelper" );
            }   // end: one line of WprHelper

        }   // end: Task<string?> Talk

        /// <summary>
        /// first word of a line and the rest
        /// </summary>
        static ( string word, string text ) Split( string line )
        {
            int space = line.IndexOf( ' ' );
            int tab = line.IndexOf( '\t' );
            int cut = space < 0 ? tab : tab < 0 ? space : Math.Min( space, tab );
            return ( cut < 0 ? ( line, "" ) : ( line.Substring( 0, cut ), line.Substring( cut + 1 ) ) );

        }   // end: Split

        /// <summary>
        /// the pipe may be opened only by this user and by Administrators
        /// </summary>
        static PipeSecurity PipeRules( )
        {
            PipeSecurity rules = new PipeSecurity( );
            using WindowsIdentity self = WindowsIdentity.GetCurrent( );
            rules.AddAccessRule( new PipeAccessRule( self.User!, PipeAccessRights.FullControl, AccessControlType.Allow ) );
            rules.AddAccessRule( new PipeAccessRule( new SecurityIdentifier( WellKnownSidType.BuiltinAdministratorsSid, null ),
                PipeAccessRights.FullControl, AccessControlType.Allow ) );
            return ( rules );

        }   // end: PipeSecurity PipeRules

        /// <summary>
        /// The report in lines of words, for the display.
        /// </summary>
        public static List<string> Describe( PerfReport report )
        {
            List<string> lines = new List<string>( );
            lines.Add( report.Recorded
                ? $"Chapter 5: the events of the demo were recorded with wpr and read back with wpaexporter, {report.Rows.Count} events, {report.Milliseconds / 1000.0:0.0} s in all."
                : $"Chapter 5: {report.Problem} ( after {report.Milliseconds / 1000.0:0.0} s )." );
            if ( report.WorkText.Length > 0 )
                lines.Add( "The work that was measured, Windows Hello available?: " + report.WorkText );
            foreach ( PerfRow row in report.Rows )
                lines.Add( $"   event {row.Number}, {row.Milliseconds:0.000} ms after the start of the recording, thread {row.Thread}: {row.Text}" );
            foreach ( string note in report.Notes )
                lines.Add( "   WprHelper: " + note );
            return ( lines );

        }   // end: List<string> Describe

        // ---------------------------------------------     Windows

        [DllImport( "kernel32.dll", SetLastError = true )]
        [return: MarshalAs( UnmanagedType.Bool )]
        static extern bool GetNamedPipeClientProcessId( Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint clientProcessId );

    }   // end: PerfCheck

}   // end: namespace WindowsHelloDemo

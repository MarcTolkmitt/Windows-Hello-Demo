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
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace WindowsHelloDemo
{
    /// <summary>
    /// Chapter 5, the part with administrator rights: the demo starts this program through UAC with one argument, the id of
    /// its pipe, and nothing else is taken from outside. It records only the provider of the demo with wpr, waits for the
    /// demo to send its events and "stop", stops, lets wpaexporter write the table and sends back only the lines of the demo.
    /// Rules:
    ///  - wpr and wpaexporter come from the Windows Performance Toolkit and start only with a valid signature, checked here.
    ///  - A recording of wpr that runs already ( another program, an earlier run ) is not touched: no recording then.
    ///  - Profile, recording and export lie in a new folder under Windows\Temp that only Administrators and SYSTEM may use:
    ///    the demo runs without rights and must not be able to change what this program gives to wpr.
    ///  - Time limits: pipe 10 s, "stop" from the demo 10 s, wpr 30 s per call, wpaexporter 60 s.
    ///  - At the end the recording is cancelled if it still runs and the folder is deleted, also after an error.
    /// Exit codes: 0 recorded, 1 failed ( reason sent ), 2 wrong argument, 3 no pipe, 4 without administrator rights.
    /// created on: 09.12.26
    /// last edit: 09.12.26
    /// </summary>
    static class WprHelper
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1";

        /// <summary>
        /// result of one tool: exit code ( -1 stopped at the time limit ), time, whole output, one line for the report
        /// </summary>
        sealed record ToolRun( int Exit, long Milliseconds, string Output, string Text );

        static int Main( string[ ] args )
        {
            if ( args.Length != 1 || !Guid.TryParseExact( args[ 0 ], "N", out Guid id ) )
                return ( 2 );
            // asynchronous: while the read for "stop" is still open, the notes must still be written ( a synchronous pipe lets the
            // write wait for the read; measured 09.12.26, the helper hung until the demo closed the pipe )
            using NamedPipeClientStream pipe = new NamedPipeClientStream( ".", PerfShared.PipeName( id ), PipeDirection.InOut, PipeOptions.Asynchronous );
            try
            {
                pipe.Connect( 10000 );
            }
            catch ( Exception error ) when ( error is TimeoutException || error is IOException )
            {   // no demo waits
                return ( 3 );
            }   // end: no demo waits
            UTF8Encoding utf8 = new UTF8Encoding( false );
            using StreamReader reader = new StreamReader( pipe, utf8, false, 1024, true );
            using StreamWriter writer = new StreamWriter( pipe, utf8, 1024, true ) { AutoFlush = true };
            return ( Record( reader, writer ) );

        }   // end: int Main

        /// <summary>
        /// the recording; every answer goes to the demo, the last line is always "end"
        /// </summary>
        static int Record( StreamReader reader, StreamWriter writer )
        {
            string? folder = null;
            string? wpr = null;
            bool started = false;
            int rows = 0;
            try
            {
                using ( WindowsIdentity self = WindowsIdentity.GetCurrent( ) )
                    if ( !new WindowsPrincipal( self ).IsInRole( WindowsBuiltInRole.Administrator ) )
                        return ( Fail( writer, "WprHelper runs without administrator rights, wpr cannot record", 4 ) );
                wpr = PerfShared.ToolkitPath( "wpr.exe" );
                string? exporter = PerfShared.ToolkitPath( "wpaexporter.exe" );
                string? catalog = PerfShared.ToolkitPath( @"Catalog\TelemetryEvents.wpaProfile" );
                if ( wpr == null || exporter == null || catalog == null )
                    return ( Fail( writer, "not found: wpr.exe, wpaexporter.exe or Catalog\\TelemetryEvents.wpaProfile of the Windows Performance Toolkit ( Windows SDK )", 1 ) );
                foreach ( string tool in new[ ] { wpr, exporter } )
                {   // only tools with a valid signature
                    SignatureResult signature = SignatureCheck.Check( tool );
                    if ( !signature.Valid )
                        return ( Fail( writer, $"not started, the signature of {Path.GetFileName( tool )} is not valid: {signature.Text}", 1 ) );
                }   // end: only tools with a valid signature

                ToolRun status = Run( wpr, 30, "-status" );
                if ( status.Exit != 0 || !status.Output.Contains( "WPR is not recording", StringComparison.Ordinal ) )
                    return ( Fail( writer, $"wpr records already ( or its state is unknown: {status.Text} ); that recording was not touched", 1 ) );

                folder = WorkFolder( out string folderNote );
                Send( writer, PerfShared.Note, folderNote );
                if ( folder == null )
                    return ( Fail( writer, "no work folder", 1 ) );
                string profile = Path.Combine( folder, "perf.wprp" );
                File.WriteAllText( profile, PerfShared.RecorderProfile( PerfShared.ProviderGuid ) );
                ToolRun start = Run( wpr, 30, "-start", profile + "!" + PerfShared.ProfileName, "-filemode" );
                if ( start.Exit != 0 )
                    return ( Fail( writer, "wpr -start: " + start.Text, 1 ) );
                started = true;

                Send( writer, PerfShared.Ready, "" );
                Task<string?> answer = reader.ReadLineAsync( );
                bool stopped = answer.Wait( 10000 ) && answer.Result == PerfShared.Stop;
                if ( !stopped )
                    Send( writer, PerfShared.Note, "no stop from the demo within 10 s, the recording was stopped all the same" );

                string etl = Path.Combine( folder, "perf.etl" );
                ToolRun stop = Run( wpr, 30, "-stop", etl );
                if ( stop.Exit != 0 )
                    return ( Fail( writer, "wpr -stop: " + stop.Text, 1 ) );
                started = false;
                long size = File.Exists( etl ) ? new FileInfo( etl ).Length : 0;
                Send( writer, PerfShared.Note, $"wpr started in {start.Milliseconds} ms and stopped in {stop.Milliseconds} ms, recording {size / 1024} KB" );

                string? exportProfile = PerfShared.ExporterProfile( File.ReadAllText( catalog ), out string problem );
                if ( exportProfile == null )
                    return ( Fail( writer, problem, 1 ) );
                string exportFile = Path.Combine( folder, "perf.wpaProfile" );
                File.WriteAllText( exportFile, exportProfile );
                string output = Path.Combine( folder, "export" );
                Directory.CreateDirectory( output );
                ToolRun export = Run( exporter, 60, "-i", etl, "-profile", exportFile, "-outputfolder", output );
                if ( export.Exit != 0 )
                    return ( Fail( writer, "wpaexporter: " + export.Text, 1 ) );
                string[ ] tables = Directory.GetFiles( output, "*.csv" );
                if ( tables.Length != 1 )
                    return ( Fail( writer, $"wpaexporter wrote {tables.Length} tables, one was expected", 1 ) );
                string[ ] lines = File.ReadAllLines( tables[ 0 ] );
                List<PerfRow>? own = PerfShared.OwnRows( lines, CultureInfo.CurrentCulture, out int skipped, out string tableProblem );
                if ( own == null )
                    return ( Fail( writer, tableProblem, 1 ) );
                Send( writer, PerfShared.Note, $"wpaexporter took {export.Milliseconds} ms, {lines.Length - 1} lines in the table, {own.Count} of the demo"
                    + ( skipped > 0 ? $", {skipped} lines of the demo not readable" : "" ) );
                foreach ( PerfRow row in own )
                    SendLine( writer, PerfShared.RowLine( row ) );
                rows = own.Count;
                return ( 0 );
            }
            catch ( Exception error )
            {   // report it, the end below still cleans up
                return ( Fail( writer, "WprHelper: " + error.GetType( ).Name + ": " + error.Message, 1 ) );
            }   // end: report it
            finally
            {
                if ( started && wpr != null )
                {   // the own recording still runs
                    ToolRun cancel = Run( wpr, 30, "-cancel" );
                    Send( writer, PerfShared.Note, cancel.Exit == 0 ? "the recording was cancelled" : "the recording was NOT cancelled: " + cancel.Text );
                }   // end: the own recording still runs
                if ( folder != null )
                {   // nothing of the recording stays
                    try
                    {
                        Directory.Delete( folder, true );
                        Send( writer, PerfShared.Note, "the work folder was deleted with the recording" );
                    }
                    catch ( Exception error )
                    {   // name it
                        Send( writer, PerfShared.Note, $"the work folder was NOT deleted ( {folder} ): {error.Message}" );
                    }   // end: name it
                }   // end: nothing of the recording stays
                Send( writer, PerfShared.End, rows.ToString( CultureInfo.InvariantCulture ) );
            }

        }   // end: int Record

        /// <summary>
        /// A new folder under Windows\Temp that only Administrators and SYSTEM may use, owner Administrators; checked after it
        /// was made ( no link, exactly these two rules ). null if that fails; the note says why or where.
        /// </summary>
        static string? WorkFolder( out string note )
        {
            string path = Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.Windows ), "Temp",
                "WHD-perf-" + Guid.NewGuid( ).ToString( "N" ) );
            SecurityIdentifier administrators = new SecurityIdentifier( WellKnownSidType.BuiltinAdministratorsSid, null );
            SecurityIdentifier system = new SecurityIdentifier( WellKnownSidType.LocalSystemSid, null );
            DirectorySecurity security = new DirectorySecurity( );
            security.SetAccessRuleProtection( true, false );
            security.SetOwner( administrators );
            foreach ( SecurityIdentifier sid in new[ ] { administrators, system } )
                security.AddAccessRule( new FileSystemAccessRule( sid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow ) );
            if ( Directory.Exists( path ) )
            {   // a new name was expected
                note = "the work folder exists already: " + path;
                return ( null );
            }   // end: a new name was expected
            new DirectoryInfo( path ).Create( security );
            DirectoryInfo made = new DirectoryInfo( path );
            DirectorySecurity got = made.GetAccessControl( );
            List<FileSystemAccessRule> rules = got.GetAccessRules( true, true, typeof( SecurityIdentifier ) ).Cast<FileSystemAccessRule>( ).ToList( );
            bool only = rules.Count == 2 && rules.All( rule => !rule.IsInherited && rule.AccessControlType == AccessControlType.Allow
                && ( rule.IdentityReference.Equals( administrators ) || rule.IdentityReference.Equals( system ) ) );
            if ( ( made.Attributes & FileAttributes.ReparsePoint ) != 0 || !only )
            {   // not the folder that was asked for
                Directory.Delete( path, true );
                note = $"the work folder was not made as asked ( link: {( made.Attributes & FileAttributes.ReparsePoint ) != 0}, {rules.Count} rules ), removed again";
                return ( null );
            }   // end: not the folder that was asked for
            note = $"work folder {path}, only Administrators and SYSTEM have access";
            return ( path );

        }   // end: string? WorkFolder

        /// <summary>
        /// starts a tool directly, without a shell and without a window; time limit, then stopped with its children
        /// </summary>
        static ToolRun Run( string tool, int limitSeconds, params string[ ] arguments )
        {
            ProcessStartInfo start = new ProcessStartInfo( tool )
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach ( string argument in arguments )
                start.ArgumentList.Add( argument );
            Stopwatch watch = Stopwatch.StartNew( );
            using Process process = Process.Start( start ) ?? throw new InvalidOperationException( Path.GetFileName( tool ) + " did not start" );
            Task<string> output = process.StandardOutput.ReadToEndAsync( );
            Task<string> errors = process.StandardError.ReadToEndAsync( );
            string name = Path.GetFileNameWithoutExtension( tool );
            if ( !process.WaitForExit( limitSeconds * 1000 ) )
            {   // hangs: stop it with its children
                process.Kill( true );
                bool gone = process.WaitForExit( 5000 );
                return ( new ToolRun( -1, watch.ElapsedMilliseconds, "", $"{name} reached the time limit of {limitSeconds} s, "
                    + ( gone ? "stopped" : $"stop requested, still running ( pid {process.Id} )" ) ) );
            }   // end: hangs
            long milliseconds = watch.ElapsedMilliseconds;
            string text = ( SignatureCheck.OutputAfterStop( output, errors, 5000 ) ?? "" )
                + ( errors.Status == TaskStatus.RanToCompletion ? "\n" + errors.Result : "" );
            string last = text.Split( '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries )
                .LastOrDefault( line => !line.StartsWith( "Press Ctrl+C", StringComparison.Ordinal ) ) ?? "no output";
            return ( new ToolRun( process.ExitCode, milliseconds, text,
                $"exit code 0x{process.ExitCode:X8} after {milliseconds} ms, {last}" ) );

        }   // end: ToolRun Run

        /// <summary>
        /// sends the reason, returns the exit code
        /// </summary>
        static int Fail( StreamWriter writer, string reason, int exitCode )
        {
            Send( writer, PerfShared.Error, reason );
            return ( exitCode );

        }   // end: int Fail

        /// <summary>
        /// one line to the demo; a demo that is gone does not stop the cleaning up
        /// </summary>
        static void Send( StreamWriter writer, string word, string text )
        {
            SendLine( writer, text.Length == 0 ? word : PerfShared.Line( word, text ) );

        }   // end: void Send

        static void SendLine( StreamWriter writer, string line )
        {
            try
            {
                writer.WriteLine( line );
            }
            catch ( Exception error ) when ( error is IOException || error is ObjectDisposedException )
            {   // the demo has closed the pipe
            }   // end: the demo has closed the pipe

        }   // end: void SendLine

    }   // end: WprHelper

}   // end: namespace WindowsHelloDemo

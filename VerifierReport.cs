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

using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace WindowsHelloDemo
{
    /// <summary>
    /// one key under Image File Execution Options as read: the program name, its values as text ( numbers as hex ) and the
    /// names of its subkeys ( appverif writes one per layer, for example "Handles-{9760941A-…}" )
    /// </summary>
    public sealed record VerifierEntry( string Program, IReadOnlyDictionary<string, string> Values, IReadOnlyList<string> SubKeys );

    /// <summary>
    /// a program the Application Verifier is switched on for: the values that switch it on and the layers
    /// </summary>
    public sealed record VerifierTarget( string Program, string GlobalFlag, string VerifierDlls, string VerifierFlags, IReadOnlyList<string> Layers );

    /// <summary>
    /// one log file in AppVerifierLogs: "&lt;program&gt;.&lt;number&gt;.dat"
    /// </summary>
    public sealed record VerifierLogFile( string Program, int Number, long Bytes, DateTime Written );

    /// <summary>
    /// what is set and what is logged: the programs it is on for, the keys without any value, how many keys there are,
    /// the folder of the logs and the logs in it
    /// </summary>
    public sealed record VerifierSettings( IReadOnlyList<VerifierTarget> Enabled, IReadOnlyList<string> WithoutValue, int Keys,
        string LogFolder, IReadOnlyList<VerifierLogFile> Logs );

    /// <summary>
    /// one stop in a log: time, layer, stop code ( a number, 0x300 … ), severity, the text of the verifier, its parameters
    /// and the stack
    /// </summary>
    public sealed record VerifierStop( string Time, string Layer, int StopCode, string Severity, string Message,
        IReadOnlyList<string> Parameters, IReadOnlyList<string> Stack );

    /// <summary>
    /// one run of a program in a log: when it started, the process id and the stops
    /// </summary>
    public sealed record VerifierSession( string Started, string Pid, IReadOnlyList<VerifierStop> Stops );

    /// <summary>
    /// a log of the Application Verifier as XML ( appverif -logtoxml ): the sessions and what could not be read
    /// </summary>
    public sealed record VerifierLogContent( string File, IReadOnlyList<VerifierSession> Sessions, IReadOnlyList<string> Problems );

    /// <summary>
    /// Chapter 7: shows for which programs the Application Verifier ( appverif.exe, Windows SDK ) is switched on, which keys
    /// it left, which logs there are, and explains a log that appverif turned into XML. Only reading: nothing is switched
    /// on or off, nothing is started, no rights needed ( Image File Execution Options can be read by every user ).
    /// Measured before ( 09.12.26, LAPTOP25, appverif 10.0.26100.7705, journal Kapitel 7 ): a probe that closes the same
    /// handle twice stopped with 0x300 in the layer Handles, under cdb and without a debugger, and the log had one entry;
    /// closing it once gave an empty log. The demo itself ran through chapter 6 under six layers without a stop. The App
    /// Certification Kit of chapter 6 switches the verifier on by itself and left 9 logs without a stop; switching off
    /// ( appverif -delete settings ) leaves the key of the program behind without values. The text "measured here" below
    /// comes from these runs.
    /// created on: 09.12.26
    /// last edit: 09.12.26
    /// </summary>
    public static class VerifierReport
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1";

        /// <summary>where Windows keeps the settings per program name</summary>
        public const string IfeoPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

        /// <summary>the bit of GlobalFlag that switches the verifier on ( FLG_APPLICATION_VERIFIER )</summary>
        public const int VerifierFlag = 0x100;

        /// <summary>largest log that is read ( the measured ones had less than 3 KB )</summary>
        public const long MaxBytes = 50L * 1024 * 1024;

        /// <summary>at most this many lines of a stack are shown</summary>
        public const int MaxStack = 12;

        /// <summary>at most this many names of keys without value are listed</summary>
        public const int MaxNames = 40;

        /// <summary>the namespace of the logs ( xmlns:avrf="Application Verifier", no address )</summary>
        static readonly XNamespace avrf = "Application Verifier";

        /// <summary>
        /// what a stop means, and what was measured here; by stop code
        /// </summary>
        static readonly Dictionary<int, ( string Checks, string Measured )> explanations = new Dictionary<int, ( string, string )>
        {
            [ 0x300 ] = ( "A function passed a handle that is not valid to Windows; most often it was closed before ( layer Handles ). The first parameter is the exception code.",
                          "a probe that closes the same handle twice ( CloseHandle through P/Invoke ) stopped here at the second call, under cdb and without a debugger ( exit code 0xC0000421 ); without the verifier the second call only returned false." )
        };

        /// <summary>
        /// the keys under Image File Execution Options of this computer ( 64-bit view; measured here: the 32-bit view
        /// WOW6432Node showed the same keys, and deleting one removed it from both )
        /// </summary>
        public static List<VerifierEntry> ReadRegistry( )
        {
            List<VerifierEntry> entries = new List<VerifierEntry>( );
            using RegistryKey machine = RegistryKey.OpenBaseKey( RegistryHive.LocalMachine, RegistryView.Registry64 );
            using RegistryKey? ifeo = machine.OpenSubKey( IfeoPath, false );
            if ( ifeo == null )
                return ( entries );
            foreach ( string name in ifeo.GetSubKeyNames( ) )
            {   // one program name
                using RegistryKey? key = ifeo.OpenSubKey( name, false );
                if ( key == null )
                    continue;
                Dictionary<string, string> values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
                foreach ( string value in key.GetValueNames( ) )
                    values[ value ] = AsText( key.GetValue( value, null, RegistryValueOptions.DoNotExpandEnvironmentNames ) );
                entries.Add( new VerifierEntry( name, values, key.GetSubKeyNames( ) ) );
            }   // end: one program name
            return ( entries );

        }   // end: List<VerifierEntry> ReadRegistry

        /// <summary>
        /// the folder the verifier writes its logs to: AppVerifierLogs in the profile of the user
        /// </summary>
        public static string LogFolder( )
        {
            return ( Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.UserProfile ), "AppVerifierLogs" ) );

        }   // end: string LogFolder

        /// <summary>
        /// the settings from the keys: on for a program when it names VerifierDlls or GlobalFlag has the bit 0x100; keys
        /// without any value are listed by name; together with the logs of the folder
        /// </summary>
        public static VerifierSettings Settings( IEnumerable<VerifierEntry> entries, string logFolder )
        {
            List<VerifierTarget> enabled = new List<VerifierTarget>( );
            List<string> withoutValue = new List<string>( );
            int keys = 0;
            foreach ( VerifierEntry entry in entries.OrderBy( e => e.Program, StringComparer.OrdinalIgnoreCase ) )
            {   // one key
                keys++;
                if ( entry.Values.Count == 0 )
                {   // no value: no effect
                    withoutValue.Add( entry.Program );
                    continue;
                }   // end: no value
                string dlls = entry.Values.TryGetValue( "VerifierDlls", out string? d ) ? d.Trim( ) : "";
                string flag = entry.Values.TryGetValue( "GlobalFlag", out string? g ) ? g.Trim( ) : "";
                long flagValue = Number( flag );
                if ( dlls.Length == 0 && ( flagValue < 0 || ( flagValue & VerifierFlag ) == 0 ) )
                    continue;
                string flags = entry.Values.TryGetValue( "VerifierFlags", out string? f ) ? f.Trim( ) : "";
                List<string> layers = entry.SubKeys.Select( s => s.Contains( "-{" ) ? s.Substring( 0, s.IndexOf( "-{", StringComparison.Ordinal ) ) : s ).ToList( );
                enabled.Add( new VerifierTarget( entry.Program, flag, dlls, flags, layers ) );
            }   // end: one key
            return ( new VerifierSettings( enabled, withoutValue, keys, logFolder, Logs( logFolder ) ) );

        }   // end: VerifierSettings Settings

        /// <summary>
        /// the log files of the folder, newest first; files that are not named "&lt;program&gt;.&lt;number&gt;.dat" are left out;
        /// an empty list when the folder does not exist
        /// </summary>
        public static List<VerifierLogFile> Logs( string folder )
        {
            List<VerifierLogFile> logs = new List<VerifierLogFile>( );
            if ( !Directory.Exists( folder ) )
                return ( logs );
            foreach ( FileInfo file in new DirectoryInfo( folder ).GetFiles( "*.dat" ) )
            {   // one file
                Match name = Regex.Match( file.Name, @"^(.+)\.(\d+)\.dat$", RegexOptions.IgnoreCase );
                if ( !name.Success || !int.TryParse( name.Groups[ 2 ].Value, out int number ) )
                    continue;
                logs.Add( new VerifierLogFile( name.Groups[ 1 ].Value, number, file.Length, file.LastWriteTime ) );
            }   // end: one file
            return ( logs.OrderByDescending( l => l.Written ).ToList( ) );

        }   // end: List<VerifierLogFile> Logs

        /// <summary>
        /// the settings in words
        /// </summary>
        public static List<string> DescribeSettings( VerifierSettings settings )
        {
            List<string> lines = new List<string>( );
            lines.Add( $"Application Verifier in the registry ( Image File Execution Options, {settings.Keys} keys ):" );
            if ( settings.Enabled.Count == 0 )
                lines.Add( "  switched on for no program." );
            foreach ( VerifierTarget target in settings.Enabled )
            {   // one program
                lines.Add( $"  switched on for {target.Program}: layers {( target.Layers.Count == 0 ? "none named" : string.Join( ", ", target.Layers ) )}" );
                lines.Add( $"               GlobalFlag {Show( target.GlobalFlag )}, VerifierDlls {Show( target.VerifierDlls )}, VerifierFlags {Show( target.VerifierFlags )}" );
            }   // end: one program
            if ( settings.WithoutValue.Count > 0 )
            {   // keys without value
                string names = string.Join( ", ", settings.WithoutValue.Take( MaxNames ) )
                    + ( settings.WithoutValue.Count > MaxNames ? $" … and {settings.WithoutValue.Count - MaxNames} more" : "" );
                lines.Add( $"  {Count( settings.WithoutValue.Count, "key" )} without any value, so without effect: {names}." );
                lines.Add( "               who wrote them, the registry does not tell; measured here: 'appverif -delete settings' and the App Certification Kit leave such keys behind." );
            }   // end: keys without value
            if ( settings.Logs.Count == 0 )
                lines.Add( $"Logs in {settings.LogFolder}: none." );
            else
            {   // the logs by program
                lines.Add( $"Logs in {settings.LogFolder}: {Count( settings.Logs.Count, "file" )}." );
                foreach ( IGrouping<string, VerifierLogFile> program in settings.Logs.GroupBy( l => l.Program, StringComparer.OrdinalIgnoreCase ) )
                {   // one program
                    VerifierLogFile newest = program.First( );
                    lines.Add( $"  {program.Key}: {Count( program.Count( ), "log" )}, the newest {newest.Written:dd.MM.yy HH:mm} ( {newest.Program}.{newest.Number}.dat, {newest.Bytes:N0} bytes )" );
                }   // end: one program
                lines.Add( "The logs are binary: 'appverif -logtoxml <log> <xml>' turns one into XML ( run here with administrator rights ), then 'Explain a verifier log'." );
            }   // end: the logs by program
            return ( lines );

        }   // end: List<string> DescribeSettings

        /// <summary>
        /// Reads a log that appverif turned into XML. Throws an InvalidDataException with the file and the reason when it is
        /// no such log, is empty, too large or no XML; a DTD is refused ( no entities, nothing loaded from elsewhere ). A
        /// stop without a stop code is named in Problems.
        /// </summary>
        public static VerifierLogContent ReadLog( string file )
        {
            FileInfo info = new FileInfo( file );
            if ( !info.Exists )
                throw new FileNotFoundException( $"'{file}' does not exist.", file );
            if ( info.Length == 0 )
                throw new InvalidDataException( $"'{file}' is not a log of the Application Verifier: the file is empty." );
            if ( info.Length > MaxBytes )
                throw new InvalidDataException( $"'{file}' is not read: {info.Length:N0} bytes, more than {MaxBytes:N0}." );
            XmlReaderSettings settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreProcessingInstructions = true,
                IgnoreComments = true
            };
            XDocument document;
            try
            {
                using FileStream stream = new FileStream( file, FileMode.Open, FileAccess.Read, FileShare.Read );
                using XmlReader reader = XmlReader.Create( stream, settings );
                document = XDocument.Load( reader );
            }
            catch ( XmlException error )
            {   // not XML, or a DTD
                throw new InvalidDataException( $"'{file}' is not a log of the Application Verifier: {error.Message}", error );
            }   // end: not XML, or a DTD
            XElement? root = document.Root;
            if ( root == null || root.Name != avrf + "logfile" )
                throw new InvalidDataException( $"'{file}' is not a log of the Application Verifier: the root is not avrf:logfile ( root: {root?.Name.LocalName ?? "none"} ). The binary logs ( .dat ) need 'appverif -logtoxml' first." );

            List<VerifierSession> sessions = new List<VerifierSession>( );
            List<string> problems = new List<string>( );
            foreach ( XElement session in root.Elements( avrf + "logSession" ) )
            {   // one run
                List<VerifierStop> stops = new List<VerifierStop>( );
                foreach ( XElement entry in session.Elements( avrf + "logEntry" ) )
                {   // one stop
                    string code = ( ( string? ) entry.Attribute( "StopCode" ) ?? "" ).Trim( );
                    long stopCode = Number( code );
                    if ( code.Length == 0 || stopCode < 0 || stopCode > int.MaxValue )
                    {   // without a stop code it cannot be explained
                        problems.Add( $"a stop without a readable stop code is left out ( '{code}', {( string? ) entry.Attribute( "Time" ) ?? ""} )" );
                        continue;
                    }   // end: without a stop code
                    List<string> parameters = entry.Elements( )
                        .Where( e => e.Name.Namespace == avrf && e.Name.LocalName.StartsWith( "parameter", StringComparison.Ordinal ) )
                        .Select( e => e.Value.Trim( ) ).ToList( );
                    List<string> stack = entry.Element( avrf + "stackTrace" )?.Elements( avrf + "trace" ).Select( t => t.Value.Trim( ) ).ToList( ) ?? new List<string>( );
                    stops.Add( new VerifierStop( ( string? ) entry.Attribute( "Time" ) ?? "", ( string? ) entry.Attribute( "LayerName" ) ?? "", ( int ) stopCode,
                        ( string? ) entry.Attribute( "Severity" ) ?? "", ( ( string? ) entry.Element( avrf + "message" ) ?? "" ).Trim( ), parameters, stack ) );
                }   // end: one stop
                sessions.Add( new VerifierSession( ( string? ) session.Attribute( "TimeStarted" ) ?? "", ( string? ) session.Attribute( "PID" ) ?? "", stops ) );
            }   // end: one run
            if ( sessions.Count == 0 )
                problems.Add( "the log holds no session" );
            return ( new VerifierLogContent( file, sessions, problems ) );

        }   // end: VerifierLogContent ReadLog

        /// <summary>
        /// what a stop means and what was measured here; null if the demo has no explanation for this stop code
        /// </summary>
        public static ( string Checks, string Measured )? Explain( int stopCode )
        {
            return ( explanations.TryGetValue( stopCode, out ( string Checks, string Measured ) text ) ? text : null );

        }   // end: Explain

        /// <summary>
        /// the log in words: one line per session, for every stop its layer, code, text, parameters, stack and explanation
        /// </summary>
        public static List<string> DescribeLog( VerifierLogContent log )
        {
            List<string> lines = new List<string>( );
            int all = log.Sessions.Sum( s => s.Stops.Count );
            lines.Add( $"Log of the Application Verifier: '{log.File}'" );
            lines.Add( $"{Count( log.Sessions.Count, "session" )}, {Count( all, "stop" )}." );
            foreach ( string problem in log.Problems )
                lines.Add( "Not read: " + problem + "." );
            foreach ( VerifierSession session in log.Sessions )
            {   // one run
                if ( session.Stops.Count == 0 )
                {   // no stop
                    lines.Add( $"  session {session.Started}, process {session.Pid}: no stop." );
                    lines.Add( "               measured here: the probe that closes a handle twice gave one entry, the same probe closing it once none; so no stop means the layers that were on did not stop the program." );
                    continue;
                }   // end: no stop
                lines.Add( $"  session {session.Started}, process {session.Pid}: {Count( session.Stops.Count, "stop" )}." );
                foreach ( VerifierStop stop in session.Stops )
                {   // one stop
                    lines.Add( $"  {stop.Severity,-8} 0x{stop.StopCode:X}  layer {stop.Layer}, {stop.Time}" );
                    lines.Add( "               the verifier: " + stop.Message );
                    if ( stop.Parameters.Count > 0 )
                        lines.Add( "               parameters: " + string.Join( " | ", stop.Parameters ) );
                    foreach ( string trace in stop.Stack.Take( MaxStack ) )
                        lines.Add( "               stack: " + trace );
                    if ( stop.Stack.Count > MaxStack )
                        lines.Add( $"               … and {stop.Stack.Count - MaxStack} more lines of the stack" );
                    ( string Checks, string Measured )? text = Explain( stop.StopCode );
                    if ( text == null )
                        lines.Add( $"               no explanation built in for 0x{stop.StopCode:X}; the text of the verifier above says what it found" );
                    else
                    {   // explanation of the demo
                        lines.Add( "               it means: " + text.Value.Checks );
                        if ( text.Value.Measured.Length > 0 )
                            lines.Add( "               measured here: " + text.Value.Measured );
                    }   // end: explanation of the demo
                }   // end: one stop
            }   // end: one run
            return ( lines );

        }   // end: List<string> DescribeLog

        /// <summary>
        /// a value of the registry as text: numbers as hex, lists joined with a space
        /// </summary>
        static string AsText( object? value )
        {
            return ( value switch
            {
                null => "",
                int i => $"0x{i:X}",
                long l => $"0x{l:X}",
                string[ ] list => string.Join( " ", list ),
                byte[ ] bytes => Convert.ToHexString( bytes ),
                _ => value.ToString( ) ?? ""
            } );

        }   // end: string AsText

        /// <summary>
        /// a number written as "0x…" ( hex, up to 32 bits, never negative ) or decimal; -1 when it is none
        /// </summary>
        static long Number( string text )
        {
            text = text.Trim( );
            if ( text.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
                return ( uint.TryParse( text.Substring( 2 ), System.Globalization.NumberStyles.HexNumber, null, out uint hex ) ? hex : -1 );
            return ( long.TryParse( text, out long dec ) && dec >= 0 ? dec : -1 );

        }   // end: long Number

        /// <summary>
        /// a number with its word, "1 stop" or "2 stops"
        /// </summary>
        static string Count( int number, string word )
        {
            return ( $"{number} {word}{( number == 1 ? "" : "s" )}" );

        }   // end: string Count

        /// <summary>
        /// a value for the text, "none" when empty
        /// </summary>
        static string Show( string value )
        {
            return ( value.Length == 0 ? "none" : value );

        }   // end: string Show

    }   // end: VerifierReport

}   // end: namespace WindowsHelloDemo

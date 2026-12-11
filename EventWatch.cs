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

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Security.Principal;
using System.Text;

namespace WindowsHelloDemo
{
    /// <summary>
    /// one event as the listener got it: time from the start in ms, source, name, the fields as "name=value", thread
    /// </summary>
    public sealed record EventRow( double Milliseconds, string Source, string Name, string Fields, int Thread );

    /// <summary>
    /// Chapter 11: the events of this program, read inside the program with an EventListener, without rights and without
    /// tracelog: the own EventSource of the demo ( chapter 5 ) and the .NET runtime ( garbage collections and exceptions ).
    /// Record listens for a while and gives one line per own event, per exception and per start of a garbage collection;
    /// every other event of the runtime is only counted. Explain runs "tracelog -l", which lists the event sessions the
    /// user may see, and tells how a session for the demo is started; starting one needs administrator rights.
    /// Measured before ( 10.12.26, LAPTOP25, journal Kapitel11/Laeufe/etw-ohne-rechte.txt ): without administrator rights
    /// "tracelog -l" showed 1 session, with them 38; "tracelog -start" was refused ( error 5, access denied ).
    /// Measured with the test ( 10.12.26, five recordings ): the runtime hands its events over in another thread, the exception
    /// 8 to 22 ms after the first own event; the time of a line is when it arrived, so an exception can stand after an own event
    /// written later.
    /// Measured ( 11.12.26, LAPTOP25, without administrator rights ): "tracelog -l" ends with exit code 0.
    /// created on: 10.12.26
    /// last edit: 11.12.26
    /// </summary>
    public static class EventWatch
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.2.0";

        /// <summary>name of the EventSource of the .NET runtime</summary>
        public const string RuntimeSource = "Microsoft-Windows-DotNETRuntime";

        /// <summary>keywords of the runtime that are switched on: garbage collection ( 0x1 ) and exceptions ( 0x8000 )</summary>
        public const long RuntimeKeywords = 0x1 | 0x8000;

        /// <summary>at most this many lines are shown, the rest is counted</summary>
        public const int MaxLines = 300;

        /// <summary>a value of a field is cut after this many characters</summary>
        public const int MaxValue = 80;

        /// <summary>
        /// after the time, the listener stays this long, because the runtime hands its events over in another thread and
        /// later than the program writes them ( measured value in the head of the test )
        /// </summary>
        public const int Drain = 1500;

        /// <summary>
        /// whether an event gets a line: every own event, an exception and the start of a garbage collection of the runtime
        /// </summary>
        public static bool Shown( string source, string name )
        {
            if ( source == PerfShared.ProviderName )
                return ( true );
            return ( source == RuntimeSource && ( IsException( name ) || IsCollection( name ) ) );

        }   // end: bool Shown

        /// <summary>
        /// whether a name of the runtime is a thrown exception: "ExceptionThrown" or a version of it ( "ExceptionThrown_V1" ),
        /// not "ExceptionThrownStop", which the runtime writes after it ( measured: one of each per exception )
        /// </summary>
        public static bool IsException( string name ) => name == "ExceptionThrown" || name.StartsWith( "ExceptionThrown_V", StringComparison.Ordinal );

        /// <summary>
        /// whether a name of the runtime is the start of a garbage collection: "GCStart" or a version of it ( "GCStart_V2" )
        /// </summary>
        public static bool IsCollection( string name ) => name == "GCStart" || name.StartsWith( "GCStart_V", StringComparison.Ordinal );

        /// <summary>
        /// the fields of an event as "name=value", separated by spaces; values in the invariant culture, line breaks and tabs
        /// as spaces, each value cut after MaxValue characters
        /// </summary>
        public static string Fields( IReadOnlyList<string>? names, IReadOnlyList<object?>? values )
        {
            if ( names == null || values == null )
                return ( "" );
            StringBuilder text = new StringBuilder( );
            for ( int i = 0; i < names.Count && i < values.Count; i++ )
            {   // one field
                string value = Convert.ToString( values[ i ], CultureInfo.InvariantCulture ) ?? "";
                value = value.Replace( '\r', ' ' ).Replace( '\n', ' ' ).Replace( '\t', ' ' );
                if ( value.Length > MaxValue )
                    value = value.Substring( 0, MaxValue ) + "…";
                if ( text.Length > 0 )
                    text.Append( ' ' );
                text.Append( names[ i ] ).Append( '=' ).Append( value );
            }   // end: one field
            return ( text.ToString( ) );

        }   // end: string Fields

        /// <summary>
        /// one event as a line: seconds, source ( the runtime as ".NET runtime" ), name, fields
        /// </summary>
        public static string Line( EventRow row )
        {
            string source = row.Source == RuntimeSource ? ".NET runtime" : row.Source;
            string seconds = ( row.Milliseconds / 1000.0 ).ToString( "0.000", CultureInfo.InvariantCulture );
            return ( $"{seconds,7} s  {source}  {row.Name}{( row.Fields.Length > 0 ? "  " + row.Fields : "" )}" );

        }   // end: string Line

        /// <summary>
        /// The words for a recording: a line per shown event ( at most MaxLines ), then the count per name of the events that
        /// were only counted ( all of the runtime: the own source is always shown, no other source is switched on ), the
        /// sources of this process, and the result line.
        /// </summary>
        public static List<string> Describe( IReadOnlyList<EventRow> rows, IReadOnlyList<string> sources, TimeSpan recorded )
        {
            List<string> words = new List<string>( );
            List<EventRow> shown = rows.Where( r => Shown( r.Source, r.Name ) ).ToList( );
            foreach ( EventRow row in shown.Take( MaxLines ) )
                words.Add( "    " + Line( row ) );
            if ( shown.Count > MaxLines )
                words.Add( $"  ... {shown.Count - MaxLines} more line{( shown.Count - MaxLines == 1 ? "" : "s" )} not shown ( at most {MaxLines} )" );
            List<string> counted = rows.Where( r => !Shown( r.Source, r.Name ) )
                .GroupBy( r => r.Name ).OrderByDescending( g => g.Count( ) ).ThenBy( g => g.Key, StringComparer.Ordinal )
                .Select( g => $"{g.Key} {g.Count( )}" ).ToList( );
            if ( counted.Count > 0 )
                words.Add( "  only counted: " + string.Join( ", ", counted ) );
            words.Add( $"  event sources in this process ( {sources.Count} ): " + string.Join( ", ", sources ) );
            int own = rows.Count( r => r.Source == PerfShared.ProviderName );
            int runtime = rows.Count( r => r.Source == RuntimeSource );
            int exceptions = rows.Count( r => r.Source == RuntimeSource && IsException( r.Name ) );
            int collections = rows.Count( r => r.Source == RuntimeSource && IsCollection( r.Name ) );
            words.Add( $"Result: {rows.Count} event{( rows.Count == 1 ? "" : "s" )} in {recorded.TotalSeconds:F0} s: {own} of this demo, {runtime} of the .NET runtime"
                + $" ( {exceptions} exception{( exceptions == 1 ? "" : "s" )}, {collections} garbage collection{( collections == 1 ? "" : "s" )} ), {shown.Count} shown." );
            return ( words );

        }   // end: List<string> Describe

        /// <summary>
        /// Listens for the given time ( or until stop ) to the own events and to the garbage collections and exceptions of
        /// the runtime, then stays Drain ms longer for the runtime. during runs at the start, after the listener is ready
        /// ( the demo writes its own events there ). Gives the words of Describe.
        /// </summary>
        public static async Task<List<string>> Record( TimeSpan time, CancellationToken stop, Action? during = null )
        {
            Stopwatch watch = Stopwatch.StartNew( );
            TimeSpan recorded;
            List<EventRow> rows;
            List<string> sources;
            using ( Listener listener = new Listener( watch ) )
            {   // listen
                during?.Invoke( );
                /* stopped early: what was recorded is still shown.
                 *  - waiting without an exception: a thrown TaskCanceledException would itself be an event of the runtime
                 *    in this recording ( measured with the test, 10.12.26: one line and one exception more )
                 */
                await Task.Delay( time, stop ).ConfigureAwait( ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext );
                recorded = watch.Elapsed;
                await Task.Delay( Drain );
                rows = listener.Rows.OrderBy( r => r.Milliseconds ).ToList( );
                sources = listener.Sources( );
            }   // end: listen
            return ( Describe( rows, sources, recorded ) );

        }   // end: Task<List<string>> Record

        /// <summary>
        /// the listener: it switches on the own source and the runtime when they are created ( also those that exist already,
        /// EventListener calls OnEventSourceCreated for them in its constructor, before the constructor of this class runs )
        /// </summary>
        sealed class Listener : EventListener
        {
            readonly ConcurrentQueue<EventRow> rows = new ConcurrentQueue<EventRow>( );
            readonly ConcurrentDictionary<string, byte> names = new ConcurrentDictionary<string, byte>( );
            readonly Stopwatch watch;

            public Listener( Stopwatch watch )
            {
                this.watch = watch;

            }   // end: Listener

            public IEnumerable<EventRow> Rows => rows;

            public List<string> Sources( ) => names.Keys.OrderBy( n => n, StringComparer.Ordinal ).ToList( );

            protected override void OnEventSourceCreated( EventSource source )
            {
                names.TryAdd( source.Name, 0 );
                if ( source.Name == PerfShared.ProviderName )
                    EnableEvents( source, EventLevel.Verbose );
                else if ( source.Name == RuntimeSource )
                    EnableEvents( source, EventLevel.Informational, ( EventKeywords ) RuntimeKeywords );

            }   // end: OnEventSourceCreated

            protected override void OnEventWritten( EventWrittenEventArgs e )
            {
                double ms = watch?.Elapsed.TotalMilliseconds ?? 0;   // watch is null while the base constructor runs
                rows.Enqueue( new EventRow( ms, e.EventSource.Name, e.EventName ?? $"event {e.EventId}",
                    Fields( e.PayloadNames, e.Payload ), e.OSThreadId > int.MaxValue ? -1 : ( int ) e.OSThreadId ) );

            }   // end: OnEventWritten

        }   // end: Listener

        /// <summary>
        /// the names of the sessions in the output of "tracelog -l" ( lines "Logger Name:" )
        /// </summary>
        public static List<string> SessionNames( IEnumerable<string> lines )
        {
            const string head = "Logger Name:";
            return ( lines.Select( l => l.Trim( ) ).Where( l => l.StartsWith( head, StringComparison.Ordinal ) )
                .Select( l => l.Substring( head.Length ).Trim( ) ).Where( n => n.Length > 0 ).ToList( ) );

        }   // end: List<string> SessionNames

        /// <summary>
        /// the lines that tell how a session for the demo is started and stopped, with the GUID of its provider
        /// </summary>
        public static List<string> SessionCommands( Guid provider )
        {
            return ( new List<string>
            {
                $"    tracelog -start WHDSession -guid #{provider} -f whd.etl",
                "    ( use the demo )",
                "    tracelog -stop WHDSession",
            } );

        }   // end: List<string> SessionCommands

        /// <summary>
        /// Explains tracelog: where it is, which sessions this program can see ( "tracelog -l", only after the signature
        /// of tracelog was found valid, time limit 20 s ), whether the program has administrator rights or is in the group
        /// 'Performance Log Users', and how a session for the demo would be started. Starts no session.
        /// </summary>
        public static async Task<List<string>> Explain( CancellationToken stop )
        {
            List<string> words = new List<string>( );
            string? tool = SignatureCheck.SdkToolPath( "tracelog.exe" );
            if ( tool == null )
            {   // no SDK
                words.Add( "tracelog.exe was not found: it is part of the Windows SDK." );
                return ( words );
            }   // end: no SDK
            words.Add( "tracelog: " + tool );
            SignatureResult own = await Task.Run( ( ) => SignatureCheck.Check( tool ), stop );
            if ( !own.Valid )
                words.Add( "  not started, its own signature is not valid: " + own.Text );
            else
            {   // list the sessions
                ( string? output, string problem ) = await Task.Run( ( ) => RunList( tool ), stop );
                if ( output == null )
                    words.Add( "  tracelog -l: " + problem );
                else
                {   // the sessions
                    List<string> sessions = SessionNames( output.Split( '\n' ) );
                    words.Add( $"  sessions this program can see ( tracelog -l ): {sessions.Count}" + ( sessions.Count > 0 ? ": " + string.Join( ", ", sessions ) : "" ) );
                }   // end: the sessions
            }   // end: list the sessions
            using WindowsIdentity identity = WindowsIdentity.GetCurrent( );
            bool admin = new WindowsPrincipal( identity ).IsInRole( WindowsBuiltInRole.Administrator );
            bool logUsers = identity.Groups?.Contains( new SecurityIdentifier( "S-1-5-32-559" ) ) ?? false;
            words.Add( $"  this program runs with administrator rights: {( admin ? "yes" : "no" )}; in the group 'Performance Log Users': {( logUsers ? "yes" : "no" )}" );
            words.Add( "  To record the events of this demo into a file ( with administrator rights; without them Windows refused the start here, error 5 ):" );
            words.AddRange( SessionCommands( PerfShared.ProviderGuid ).Select( l => "  " + l ) );
            words.Add( "  Without rights a program sees only the sessions it may use; chapter 5 records the same events with wpr, chapter 11 reads them inside the program." );
            return ( words );

        }   // end: Task<List<string>> Explain

        /// <summary>
        /// the reason of a program that ended with an exit code other than 0: the code and the first line of the errors,
        /// or of the output if there are no errors
        /// </summary>
        public static string Failed( int code, string errors, string output )
        {
            string? line = errors.Split( '\n' ).Select( l => l.Trim( ) ).FirstOrDefault( l => l.Length > 0 )
                ?? output.Split( '\n' ).Select( l => l.Trim( ) ).FirstOrDefault( l => l.Length > 0 );
            return ( $"ended with exit code {code}" + ( line != null ? ": " + line : ", without a message" ) );

        }   // end: string Failed

        /// <summary>
        /// runs the tool with one argument ( "tracelog -l" ) and a time limit of 20 s; the output, or null and the reason
        /// ( also when it ends with an exit code other than 0 ). Never throws.
        /// </summary>
        public static ( string? output, string problem ) RunList( string tool, string argument = "-l" )
        {
            try
            {
                ProcessStartInfo start = new ProcessStartInfo( tool )
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                start.ArgumentList.Add( argument );
                using Process process = Process.Start( start ) ?? throw new InvalidOperationException( "the process did not start" );
                Task<string> output = process.StandardOutput.ReadToEndAsync( );
                Task<string> errors = process.StandardError.ReadToEndAsync( );
                if ( !process.WaitForExit( 20000 ) )
                {   // hangs
                    try
                    {
                        process.Kill( true );
                    }
                    catch ( InvalidOperationException )
                    {   // ended in the meantime
                    }   // end: ended in the meantime
                    return ( null, process.WaitForExit( 5000 ) ? "time limit of 20 s reached, stopped" : $"time limit of 20 s reached, still running ( pid {process.Id} )" );
                }   // end: hangs
                if ( !output.Wait( 5000 ) || !errors.Wait( 5000 ) )
                    return ( null, "the output was not complete after 5 s" );
                if ( process.ExitCode != 0 )
                    return ( null, Failed( process.ExitCode, errors.Result, output.Result ) );
                return ( output.Result, "" );
            }
            catch ( Exception error )
            {   // the demo goes on
                return ( null, "could not run: " + error.Message );
            }   // end: the demo goes on

        }   // end: ( string?, string ) RunList

    }   // end: EventWatch

}   // end: namespace WindowsHelloDemo

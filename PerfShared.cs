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

using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace WindowsHelloDemo
{
    /// <summary>
    /// The events of the demo ( chapter 5 ): one provider, one kind of event with a number and a text.
    /// </summary>
    [EventSource( Name = PerfShared.ProviderName )]
    public sealed class DemoEvents : EventSource
    {
        /// <summary>the one instance</summary>
        public static readonly DemoEvents Log = new DemoEvents( );

        /// <summary>
        /// one step of the demo
        /// </summary>
        [Event( 1, Level = EventLevel.Informational )]
        public void Step( int number, string text ) => WriteEvent( 1, number, text );

    }   // end: DemoEvents

    /// <summary>
    /// one event of the demo as read back from the recording: time from the start of the recording, number, text, thread
    /// </summary>
    public sealed record PerfRow( double Milliseconds, int Number, string Text, int Thread );

    /// <summary>
    /// What the demo ( without rights ) and WprHelper ( with administrator rights ) of chapter 5 share: the name of the
    /// provider, the name of the pipe, the lines they send each other, the recording profile for wpr, the export profile for
    /// wpaexporter and reading its CSV file. Only text and numbers, nothing is started here; the helper compiles the same file.
    /// Measured before ( 09.12.26, LAPTOP25, probe WprProbe in the journal ): wpr -start needs administrator rights ( without
    /// them 0x80070005 ); with them a profile with only this provider records its events and nothing before the start;
    /// wpaexporter with TelemetryEvents.wpaProfile shows them only without its filter on the telemetry keyword, and one line per
    /// event only without grouping and without the sums of the fields.
    /// created on: 09.12.26
    /// last edit: 09.12.26
    /// </summary>
    public static class PerfShared
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1";

        /// <summary>name of the provider of the demo</summary>
        public const string ProviderName = "WindowsHelloDemo";

        /// <summary>name of the profile inside the recording profile</summary>
        public const string ProfileName = "WHDPerf";

        // the lines of the pipe: helper to demo "ready", "row …", "note …", "error …", "end <rows>"; demo to helper "stop"
        /// <summary>helper: the recording runs</summary>
        public const string Ready = "ready";
        /// <summary>demo: the events are sent, stop the recording</summary>
        public const string Stop = "stop";
        /// <summary>helper: one event of the demo</summary>
        public const string Row = "row";
        /// <summary>helper: something the demo shows</summary>
        public const string Note = "note";
        /// <summary>helper: the recording failed</summary>
        public const string Error = "error";
        /// <summary>helper: last line, with the number of rows</summary>
        public const string End = "end";

        // the parts of TelemetryEvents.wpaProfile that the export changes, each with the number of places ( measured 09.12.26 )
        internal const string FilterText = "InitialFilterQuery=\"[Keyword]:&amp;=&quot;0x0002000000000000&quot;\"";
        internal const string GroupText = "KeyColumnCount=\"9\" LeftFrozenColumnCount=\"8\"";
        internal const string SumText = "AggregationMode=\"Sum\" IsVisible=\"True\" SortPriority";
        internal const int FilterPlaces = 2;
        internal const int GroupPlaces = 2;
        internal const int SumPlaces = 42;

        /// <summary>
        /// GUID of the provider, the way EventSource makes it from the name
        /// </summary>
        public static Guid ProviderGuid => EventSource.GetGuid( typeof( DemoEvents ) );

        /// <summary>
        /// name of the pipe for one recording
        /// </summary>
        public static string PipeName( Guid id ) => "Windows-Hello-Demo-perf-" + id.ToString( "N" );

        /// <summary>
        /// Path of a tool of the Windows Performance Toolkit ( wpr.exe, wpaexporter.exe, the catalog of profiles ), null if it
        /// is missing.
        /// </summary>
        public static string? ToolkitPath( string name )
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey( RegistryHive.LocalMachine, RegistryView.Registry32 );
            using RegistryKey? roots = baseKey.OpenSubKey( @"SOFTWARE\Microsoft\Windows Kits\Installed Roots" );
            if ( roots?.GetValue( "KitsRoot10" ) is not string kitsRoot )
                return ( null );
            string path = Path.Combine( kitsRoot, "Windows Performance Toolkit", name );
            return ( File.Exists( path ) ? path : null );

        }   // end: string? ToolkitPath

        /// <summary>
        /// The recording profile for wpr: only the given provider, no kernel, written to a file.
        /// </summary>
        public static string RecorderProfile( Guid provider )
        {
            return (
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<WindowsPerformanceRecorder Version=""1.0"">
  <Profiles>
    <EventCollector Id=""EC_WHDPerf"" Name=""Windows-Hello-Demo"">
      <BufferSize Value=""64""/>
      <Buffers Value=""8""/>
    </EventCollector>
    <EventProvider Id=""EP_WHDPerf"" Name=""{provider}""/>
    <Profile Id=""{ProfileName}.Verbose.File"" Name=""{ProfileName}"" Description=""only the events of Windows-Hello-Demo"" LoggingMode=""File"" DetailLevel=""Verbose"">
      <Collectors>
        <EventCollectorId Value=""EC_WHDPerf"">
          <EventProviders>
            <EventProviderId Value=""EP_WHDPerf""/>
          </EventProviders>
        </EventCollectorId>
      </Collectors>
    </Profile>
  </Profiles>
</WindowsPerformanceRecorder>
" );

        }   // end: string RecorderProfile

        /// <summary>
        /// The export profile for wpaexporter, made from TelemetryEvents.wpaProfile of the toolkit: without the filter on the
        /// telemetry keyword, without grouping and without the sums of the fields, so that every event gets its own line.
        /// Only when every part is found exactly as often as measured; otherwise null and the reason ( another version of the
        /// toolkit: rather no export than a wrong one ).
        /// </summary>
        public static string? ExporterProfile( string original, out string problem )
        {
            int filters = Count( original, FilterText );
            int groups = Count( original, GroupText );
            int sums = Count( original, SumText );
            if ( filters != FilterPlaces || groups != GroupPlaces || sums != SumPlaces )
            {   // not the profile that was measured
                problem = $"the export profile of the toolkit is not the measured one ( filter {filters} of {FilterPlaces}, grouping {groups} of {GroupPlaces}, sums {sums} of {SumPlaces} )";
                return ( null );
            }   // end: not the profile that was measured
            problem = "";
            return ( original.Replace( FilterText, "InitialFilterQuery=\"\"" )
                .Replace( GroupText, "KeyColumnCount=\"0\" LeftFrozenColumnCount=\"0\"" )
                .Replace( SumText, "IsVisible=\"True\" SortPriority" ) );

        }   // end: string? ExporterProfile

        /// <summary>
        /// how often a text occurs, without overlapping
        /// </summary>
        internal static int Count( string text, string part )
        {
            int count = 0;
            for ( int at = text.IndexOf( part, StringComparison.Ordinal ); at >= 0; at = text.IndexOf( part, at + part.Length, StringComparison.Ordinal ) )
                count++;
            return ( count );

        }   // end: int Count

        /// <summary>
        /// The fields of one CSV line: separated by commas, a field in quotes may hold commas, two quotes stand for one.
        /// </summary>
        public static List<string> CsvFields( string line )
        {
            List<string> fields = new List<string>( );
            System.Text.StringBuilder field = new System.Text.StringBuilder( );
            bool quoted = false;
            for ( int i = 0; i < line.Length; i++ )
            {   // one character
                char c = line[ i ];
                if ( quoted )
                {   // inside quotes
                    if ( c == '"' && i + 1 < line.Length && line[ i + 1 ] == '"' )
                    {   // two quotes: one quote in the field
                        field.Append( '"' );
                        i++;
                    }   // end: two quotes
                    else if ( c == '"' )
                        quoted = false;
                    else
                        field.Append( c );
                }   // end: inside quotes
                else if ( c == '"' )
                    quoted = true;
                else if ( c == ',' )
                {   // end of a field
                    fields.Add( field.ToString( ) );
                    field.Clear( );
                }   // end: end of a field
                else
                    field.Append( c );
            }   // end: one character
            fields.Add( field.ToString( ) );
            return ( fields );

        }   // end: List<string> CsvFields

        /// <summary>
        /// The events of the demo from the CSV file of wpaexporter ( table Generic Events ): only lines whose provider is
        /// ProviderName; the time is written in the culture of wpaexporter ( measured: "0,033044100" with a German Windows ).
        /// Lines that cannot be read are counted in skipped. Without the needed columns: null and the reason.
        /// </summary>
        public static List<PerfRow>? OwnRows( IReadOnlyList<string> lines, CultureInfo culture, out int skipped, out string problem )
        {
            skipped = 0;
            problem = "";
            if ( lines.Count == 0 )
            {   // nothing exported
                problem = "the export is empty";
                return ( null );
            }   // end: nothing exported
            List<string> head = CsvFields( lines[ 0 ] );
            int provider = head.IndexOf( "Provider Name" );
            int number = head.IndexOf( "Field 1" );
            int text = head.IndexOf( "Field 2" );
            int thread = head.IndexOf( "ThreadId" );
            int time = head.IndexOf( "Time (s)" );
            if ( provider < 0 || number < 0 || text < 0 || thread < 0 || time < 0 )
            {   // another table or another version
                problem = "the export lacks a column ( Provider Name, Field 1, Field 2, ThreadId, Time (s) )";
                return ( null );
            }   // end: another table or another version
            int needed = new[ ] { provider, number, text, thread, time }.Max( );
            List<PerfRow> rows = new List<PerfRow>( );
            foreach ( string line in lines.Skip( 1 ) )
            {   // one line of the table
                List<string> fields = CsvFields( line );
                if ( fields.Count <= needed || fields[ provider ] != ProviderName )
                    continue;
                if ( !int.TryParse( fields[ number ], NumberStyles.Integer, culture, out int n )
                    || !int.TryParse( fields[ thread ], NumberStyles.Integer, culture, out int t )
                    || !double.TryParse( fields[ time ], NumberStyles.Float, culture, out double seconds ) )
                {   // an own line that cannot be read
                    skipped++;
                    continue;
                }   // end: an own line that cannot be read
                rows.Add( new PerfRow( seconds * 1000.0, n, fields[ text ], t ) );
            }   // end: one line of the table
            return ( rows );

        }   // end: List<PerfRow>? OwnRows

        /// <summary>
        /// one event as a line of the pipe: "row", milliseconds, number, thread, text, separated by tabs, invariant culture;
        /// tabs and line breaks in the text become spaces
        /// </summary>
        public static string RowLine( PerfRow row )
        {
            string text = row.Text.Replace( '\t', ' ' ).Replace( '\r', ' ' ).Replace( '\n', ' ' );
            return ( string.Join( "\t", Row, row.Milliseconds.ToString( "0.000", CultureInfo.InvariantCulture ),
                row.Number.ToString( CultureInfo.InvariantCulture ), row.Thread.ToString( CultureInfo.InvariantCulture ), text ) );

        }   // end: string RowLine

        /// <summary>
        /// reads a line of RowLine; null if it is not one
        /// </summary>
        public static PerfRow? ParseRow( string line )
        {
            string[ ] parts = line.Split( '\t', 5 );
            if ( parts.Length != 5 || parts[ 0 ] != Row
                || !double.TryParse( parts[ 1 ], NumberStyles.Float, CultureInfo.InvariantCulture, out double ms )
                || !int.TryParse( parts[ 2 ], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number )
                || !int.TryParse( parts[ 3 ], NumberStyles.Integer, CultureInfo.InvariantCulture, out int thread ) )
                return ( null );
            return ( new PerfRow( ms, number, parts[ 4 ], thread ) );

        }   // end: PerfRow? ParseRow

        /// <summary>
        /// "word text" with one word of the pipe; the text without line breaks
        /// </summary>
        public static string Line( string word, string text ) => word + " " + text.Replace( '\r', ' ' ).Replace( '\n', ' ' );

    }   // end: PerfShared

}   // end: namespace WindowsHelloDemo

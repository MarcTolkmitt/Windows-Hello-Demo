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
using System.Xml;
using System.Xml.Linq;

namespace WindowsHelloDemo
{
    /// <summary>
    /// one test of a report: its number ( INDEX, the same in every language ), the requirement it belongs to, its name and
    /// description in the language of the report, the result ( PASS, WARNING, FAIL … ), the messages of the kit, and whether
    /// the kit marks it optional ( OPTIONAL="TRUE": it does not count for the overall result )
    /// </summary>
    public sealed record CertTest( int Index, int Requirement, string Name, string Description, string Result, IReadOnlyList<string> Messages,
        bool Optional = false );

    /// <summary>
    /// a report of the App Certification Kit as read: the file, the overall result, the version of the kit, the language,
    /// the time, the tests in the order of the file, what could not be read ( problems ), and the kind of app the kit
    /// tested ( APP_TYPE: "Desktop" for an installer, "Centennial" for a packaged desktop app, MSIX )
    /// </summary>
    public sealed record CertReportContent( string File, string Overall, string KitVersion, string Language, string Time,
        IReadOnlyList<CertTest> Tests, IReadOnlyList<string> Problems, string AppType = "" );

    /// <summary>
    /// one test whose result differs between two reports; "missing" when the test is only in one of them
    /// </summary>
    public sealed record CertChange( int Index, string Name, string Before, string After );

    /// <summary>
    /// Chapter 6: reads a report of the Windows App Certification Kit ( appcert.exe, Windows SDK ), explains it in words and
    /// compares two of them. Only reading: nothing is started, nothing is written, no rights needed.
    /// The tests are recognised by their number ( INDEX ), not by their name: the kit writes the names in the language of
    /// Windows ( measured: German on this computer ).
    /// Measured before ( 09.12.26, LAPTOP25, kit 10.0.26100.7705, journal Kapitel 6 ): a probe installer of the WPF template
    /// EmptyWPFwithScroll gave 17 PASS and 6 WARNING; with ARPNOMODIFY, ARPINSTALLLOCATION and a signature 20 PASS and
    /// 3 WARNING ( tests 12, 7 and 2 changed ). The same template as an MSIX package ( APP_TYPE "Centennial", 24 tests,
    /// 11 of them optional ) gave 22 PASS, 88 FAIL ( optional ) and 92 WARNING, overall WARNING; with PerMonitorV2 in the
    /// manifest of the exe only 92 changed, and the overall result became PASS although 88 still failed: the kit does not
    /// count optional tests. The text "measured here" below comes from these runs; what a test checks follows the
    /// description the kit gives for it.
    /// created on: 09.12.26
    /// last edit: 09.12.26
    /// </summary>
    public static class CertReport
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1.2";

        /// <summary>largest report that is read ( the measured ones had 36 and 41 KB )</summary>
        public const long MaxBytes = 50L * 1024 * 1024;

        /// <summary>at most this many messages of one test are shown</summary>
        public const int MaxMessages = 10;

        /// <summary>
        /// what a test checks, and for the tests that warned here what was measured and what helped; by number ( INDEX )
        /// </summary>
        static readonly Dictionary<int, ( string Checks, string Measured )> explanations = new Dictionary<int, ( string, string )>
        {
            [ 12 ] = ( "After the uninstall nothing of the program may be left: files, folders, its key under 'Software'. The kit uninstalls with the command that 'Installed apps' shows for the program.",
                       "WiX writes 'MsiExec.exe /I{…}' there, which means 'change'; the kit started it as it stands, and the program stayed. With the property ARPNOMODIFY = 1 the command becomes 'MsiExec.exe /X{…}' and the test passed." ),
            [ 8 ] = ( "The installer must not restart the computer by itself.", "" ),
            [ 9 ] = ( "The uninstaller must not restart the computer by itself.", "" ),
            [ 5 ] = ( "What the installer writes under 'Software' in the registry.", "" ),
            [ 34 ] = ( "Registry writes during the installation for one user that the kit thinks invalid.", "" ),
            [ 7 ] = ( "A program for all users belongs under 'Program Files'. The kit takes the place from the entry of the program in 'Installed apps'.",
                      "Without the property ARPINSTALLLOCATION the entry has no place, and the kit took the folder the installer was started from. With ARPINSTALLLOCATION = [INSTALLFOLDER] the test passed." ),
            [ 3 ] = ( "Files written into the Windows folder or the root of the system drive.",
                      "Four files '~DF….TMP' in C:\\Windows\\SystemTemp in both runs, also with the corrected installer. Most likely Windows Installer itself writes them ( assumption, not proven )." ),
            [ 41 ] = ( "Entries that start the program when Windows starts or a user signs in.", "" ),
            [ 2 ] = ( "Every program file, library and the installer itself needs a valid Authenticode signature, embedded or through a catalog ( chapter 3 ).",
                      "exe, dll and installer were not signed. Signed ( with a certificate that only this computer trusts ) the test passed." ),
            [ 4 ] = ( "The files fit the platform they are installed for ( x86, x64, ARM64 ).", "" ),
            [ 6 ] = ( "The installation checks the version of Windows properly, for example it does not refuse a newer one.", "" ),
            [ 11 ] = ( "The level the program asks for in its manifest ( requestedExecutionLevel, for example 'asInvoker' ).", "" ),
            [ 1 ] = ( "The program does not block a restart or a sign-out of Windows.", "" ),
            [ 10 ] = ( "No service or driver of the program loads in safe mode.", "" ),
            [ 16 ] = ( "The logs of Application Verifier ( AppVerifier ) from the checks for several users.", "" ),
            [ 15 ] = ( "Registry writes during the installation for several users.", "" ),
            [ 13 ] = ( "The installer for all users does not write into the folder of one user.", "" ),
            [ 21 ] = ( "The kit starts the program through its shortcut in the Start menu and watches for crashes and hangs.",
                       "Without a Start menu shortcut the kit stops the whole run: 'No shortcut detected' ( measured with another installer )." ),
            [ 22 ] = ( "Compatibility fixes of Windows ( shims ) that the program would need.", "" ),
            [ 20 ] = ( "Libraries loaded into every program through AppInit_DLLs.", "" ),
            [ 64 ] = ( "The program file has a manifest that names the versions of Windows it was tested with ( <compatibility>, supportedOS ).",
                       "The WPF template has no such manifest. Not added here: the template is the author's ( not tried whether the test then passes )." ),
            [ 33 ] = ( "How the program files were built: the security settings the kit expects in them.", "" ),
            [ 65 ] = ( "The manifest says that the program handles a high DPI value itself ( dpiAware, dpiAwareness ).",
                       "The WPF template has no such entry in a manifest, though WPF draws with the DPI of the screen. Not added here ( as test 64 )." ),
            [ 88 ] = ( "Program files of a package should not refer to functions that start other programs ( for example ShellExecuteW ) or name blocked programs such as cmd.exe or powershell.exe. An optional test: it does not count for the overall result.",
                       "The exe of the template refers to shell32.dll!ShellExecuteW, the dll does not. The exe is the start program ( apphost ) that .NET puts in front of every application; every apphost.exe of the installed .NET packs contains the reference. Not changed here, and the overall result stays untouched by it." ),
            [ 92 ] = ( "The program declares that it handles DPI per monitor ( PerMonitorV2 in the manifest of the exe ) or calls the DPI functions such as SetProcessDpiAwarenessContext.",
                       "The exe of the template names neither. With <dpiAwareness>PerMonitorV2</dpiAwareness> written into the manifest of the exe ( mt.exe, then signed again ) the test passed and nothing else changed. Not added to the template ( as test 64 )." ),
        };

        /// <summary>
        /// what was measured about a test that passed: shown under it, because the PASS alone would claim more; by number
        /// </summary>
        static readonly Dictionary<int, string> passNotes = new Dictionary<int, string>
        {
            [ 46 ] = "The package must not contain debug builds of its program files. The log of the kit shows that it could not read the .NET 10 library ( 'System.Runtime 10.0' not resolved ) and passed the test anyway: the PASS does not include that library.",
        };

        /// <summary>
        /// Reads a report. Throws an InvalidDataException with the file and the reason when it is no report of the kit, is
        /// empty, too large or no XML; a DTD is refused ( no entities, nothing loaded from elsewhere ). Tests without a
        /// number, a second test with the same number and a test without a result are named in Problems.
        /// </summary>
        public static CertReportContent Read( string file )
        {
            FileInfo info = new FileInfo( file );
            if ( !info.Exists )
                throw new FileNotFoundException( $"'{file}' does not exist.", file );
            if ( info.Length == 0 )
                throw new InvalidDataException( $"'{file}' is not a report of the App Certification Kit: the file is empty." );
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
                throw new InvalidDataException( $"'{file}' is not a report of the App Certification Kit: {error.Message}", error );
            }   // end: not XML, or a DTD
            XElement? root = document.Root;
            if ( root == null || root.Name.LocalName != "REPORT" || root.Element( "REQUIREMENTS" ) == null )
                throw new InvalidDataException( $"'{file}' is not a report of the App Certification Kit: it has no REPORT with REQUIREMENTS ( root: {root?.Name.LocalName ?? "none"} )." );

            List<CertTest> tests = new List<CertTest>( );
            List<string> problems = new List<string>( );
            HashSet<int> seen = new HashSet<int>( );
            foreach ( XElement requirement in root.Element( "REQUIREMENTS" )!.Elements( "REQUIREMENT" ) )
            {   // one requirement with its tests
                int.TryParse( ( string? ) requirement.Attribute( "NUMBER" ), out int number );
                foreach ( XElement test in requirement.Elements( "TEST" ) )
                {   // one test
                    string name = ( string? ) test.Attribute( "NAME" ) ?? "";
                    if ( !int.TryParse( ( string? ) test.Attribute( "INDEX" ), out int index ) || index <= 0 )
                    {   // without a number it cannot be explained or compared
                        problems.Add( $"a test without a number is left out: '{name}'" );
                        continue;
                    }   // end: without a number
                    if ( !seen.Add( index ) )
                    {   // the number twice
                        problems.Add( $"test {index} appears twice, the second one is left out: '{name}'" );
                        continue;
                    }   // end: the number twice
                    string result = ( ( string? ) test.Element( "RESULT" ) ?? "" ).Trim( ).ToUpperInvariant( );
                    if ( result.Length == 0 )
                    {   // no result
                        problems.Add( $"test {index} has no result: '{name}'" );
                        result = "NO RESULT";
                    }   // end: no result
                    List<string> messages = test.Element( "MESSAGES" )?.Elements( "MESSAGE" )
                        .Select( m => ( string? ) m.Attribute( "TEXT" ) ?? "" ).Where( t => t.Length > 0 ).ToList( ) ?? new List<string>( );
                    bool optional = string.Equals( ( ( string? ) test.Attribute( "OPTIONAL" ) ?? "" ).Trim( ), "TRUE", StringComparison.OrdinalIgnoreCase );
                    tests.Add( new CertTest( index, number, name, ( string? ) test.Attribute( "DESCRIPTION" ) ?? "", result, messages, optional ) );
                }   // end: one test
            }   // end: one requirement
            if ( tests.Count == 0 )
                problems.Add( "the report holds no test" );
            string overall = ( ( string? ) root.Attribute( "OVERALL_RESULT" ) ?? "" ).Trim( ).ToUpperInvariant( );
            if ( overall.Length == 0 )
            {   // no overall result
                problems.Add( "the report has no overall result" );
                overall = "NO RESULT";
            }   // end: no overall result
            return ( new CertReportContent( file, overall,
                ( string? ) root.Attribute( "VERSION" ) ?? "", ( string? ) root.Attribute( XNamespace.Xml + "lang" ) ?? "",
                ( string? ) root.Attribute( "ReportGenerationTime" ) ?? "", tests, problems, ( ( string? ) root.Attribute( "APP_TYPE" ) ?? "" ).Trim( ) ) );

        }   // end: CertReportContent Read

        /// <summary>
        /// what a test checks and what was measured here; null if the demo has no explanation for this number
        /// </summary>
        public static ( string Checks, string Measured )? Explain( int index )
        {
            return ( explanations.TryGetValue( index, out ( string Checks, string Measured ) text ) ? text : null );

        }   // end: Explain

        /// <summary>
        /// what was measured about a test that passed; null if there is nothing
        /// </summary>
        public static string? PassNote( int index )
        {
            return ( passNotes.TryGetValue( index, out string? text ) ? text : null );

        }   // end: PassNote

        /// <summary>
        /// the overall result the tests give, the optional ones left out as the kit does: FAIL if one failed, WARNING if
        /// one warned, PASS if all passed, else the result that is neither ( for example NO RESULT )
        /// </summary>
        public static string OverallOf( IEnumerable<CertTest> tests )
        {
            List<string> results = tests.Where( t => !t.Optional ).Select( t => t.Result ).Distinct( ).ToList( );
            if ( results.Contains( "FAIL" ) )
                return ( "FAIL" );
            if ( results.Contains( "WARNING" ) )
                return ( "WARNING" );
            return ( results.FirstOrDefault( r => r != "PASS" ) ?? "PASS" );

        }   // end: string OverallOf

        /// <summary>
        /// the report in words: one line per test that passed, the messages and the explanation for every other one
        /// </summary>
        public static List<string> Describe( CertReportContent report )
        {
            List<string> lines = new List<string>( );
            string counts = string.Join( ", ", report.Tests.GroupBy( t => t.Result ).OrderBy( g => g.Key == "PASS" ? 0 : 1 )
                .Select( g => $"{g.Count( )} {g.Key}" ) );
            lines.Add( $"Report of the App Certification Kit {report.KitVersion}, {report.Time}, language {report.Language}: '{report.File}'" );
            if ( report.AppType.Length > 0 )
                lines.Add( $"Kind of app: {report.AppType}{KindInWords( report.AppType )}." );
            lines.Add( report.Tests.Count == 0 ? $"Overall result: {report.Overall}; no tests." : $"Overall result: {report.Overall}; {report.Tests.Count} tests: {counts}." );
            int optional = report.Tests.Count( t => t.Optional );
            if ( optional > 0 )
                lines.Add( $"{optional} of the tests are optional: the kit does not count them for the overall result." );
            string fromTests = OverallOf( report.Tests );
            if ( report.Tests.Count > 0 && report.Overall != "NO RESULT" && fromTests != report.Overall )
                lines.Add( $"Note: the tests give {fromTests}, the report says {report.Overall}." );
            foreach ( string problem in report.Problems )
                lines.Add( "Not read: " + problem + "." );
            foreach ( CertTest test in report.Tests )
            {   // one test
                lines.Add( $"  {test.Result,-8} {test.Index,3}  {test.Name}" + ( test.Optional ? "  ( optional )" : "" ) );
                if ( test.Result == "PASS" )
                {   // passed: only what was measured about it
                    string? note = PassNote( test.Index );
                    if ( note != null )
                        lines.Add( "               measured here: " + note );
                    continue;
                }   // end: passed
                foreach ( string message in test.Messages.Take( MaxMessages ) )
                    lines.Add( "               the kit: " + message );
                if ( test.Messages.Count > MaxMessages )
                    lines.Add( $"               … and {test.Messages.Count - MaxMessages} more messages" );
                ( string Checks, string Measured )? text = Explain( test.Index );
                if ( text == null )
                    lines.Add( $"               no explanation built in for test {test.Index}; the kit describes it: {test.Description}" );
                else
                {   // explanation of the demo
                    lines.Add( "               it checks: " + text.Value.Checks );
                    if ( text.Value.Measured.Length > 0 )
                        lines.Add( "               measured here: " + text.Value.Measured );
                }   // end: explanation of the demo
            }   // end: one test
            return ( lines );

        }   // end: List<string> Describe

        /// <summary>
        /// the kinds of app measured here in words, empty for any other
        /// </summary>
        static string KindInWords( string appType )
        {
            return ( appType switch
            {
                "Desktop" => " ( a desktop program with an installer )",
                "Centennial" => " ( a desktop program in a package, MSIX )",
                _ => ""
            } );

        }   // end: string KindInWords

        /// <summary>
        /// the tests whose result differs, by number; a test in only one report counts as changed ( "missing" on the other side )
        /// </summary>
        public static List<CertChange> Compare( CertReportContent before, CertReportContent after )
        {
            Dictionary<int, CertTest> old = before.Tests.ToDictionary( t => t.Index );
            Dictionary<int, CertTest> now = after.Tests.ToDictionary( t => t.Index );
            List<CertChange> changes = new List<CertChange>( );
            foreach ( int index in old.Keys.Union( now.Keys ).OrderBy( i => i ) )
            {   // one number
                string was = old.TryGetValue( index, out CertTest? a ) ? a.Result : "missing";
                string isNow = now.TryGetValue( index, out CertTest? b ) ? b.Result : "missing";
                if ( was != isNow )
                    changes.Add( new CertChange( index, ( b ?? a )!.Name, was, isNow ) );
            }   // end: one number
            return ( changes );

        }   // end: List<CertChange> Compare

        /// <summary>
        /// the comparison in words
        /// </summary>
        public static List<string> DescribeChanges( CertReportContent before, CertReportContent after )
        {
            List<CertChange> changes = Compare( before, after );
            List<string> lines = new List<string>
            {
                $"Before: {before.Overall}, {before.Time}, '{before.File}'",
                $"After:  {after.Overall}, {after.Time}, '{after.File}'"
            };
            if ( before.KitVersion != after.KitVersion )
                lines.Add( $"Note: two versions of the kit ( {before.KitVersion} and {after.KitVersion} ); a test may have changed with it." );
            bool kinds = before.AppType != after.AppType;
            if ( kinds )
                lines.Add( $"Note: two kinds of app ( {Kind( before )} and {Kind( after )} ); the kit runs other tests for each, the tests in only one report are listed by number." );
            foreach ( string problem in before.Problems )
                lines.Add( "Not read before: " + problem + "." );
            foreach ( string problem in after.Problems )
                lines.Add( "Not read after: " + problem + "." );
            if ( kinds )
            {   // the tests of one kind only, in one line each
                List<int> onlyBefore = changes.Where( c => c.After == "missing" ).Select( c => c.Index ).ToList( );
                List<int> onlyAfter = changes.Where( c => c.Before == "missing" ).Select( c => c.Index ).ToList( );
                if ( onlyBefore.Count > 0 )
                    lines.Add( $"Only before ( {onlyBefore.Count} ): {string.Join( ", ", onlyBefore )}." );
                if ( onlyAfter.Count > 0 )
                    lines.Add( $"Only after ( {onlyAfter.Count} ): {string.Join( ", ", onlyAfter )}." );
                changes = changes.Where( c => c.Before != "missing" && c.After != "missing" ).ToList( );
                int both = before.Tests.Select( t => t.Index ).Intersect( after.Tests.Select( t => t.Index ) ).Count( );
                lines.Add( changes.Count == 0 ? $"No test in both changed ( {both} tests )." : $"{changes.Count} of {both} tests in both changed:" );
            }   // end: the tests of one kind only
            else
            {   // the same kind
                int all = before.Tests.Select( t => t.Index ).Union( after.Tests.Select( t => t.Index ) ).Count( );
                lines.Add( changes.Count == 0 ? $"No test changed ( {all} tests )." : $"{changes.Count} of {all} tests changed:" );
            }   // end: the same kind
            foreach ( CertChange change in changes )
                lines.Add( $"  {change.Index,3}  {change.Before} -> {change.After}  {change.Name}" );
            return ( lines );

        }   // end: List<string> DescribeChanges

        /// <summary>
        /// the kind of app of a report for a sentence, "no kind" when the report names none
        /// </summary>
        static string Kind( CertReportContent report )
        {
            return ( report.AppType.Length > 0 ? report.AppType : "no kind" );

        }   // end: string Kind

    }   // end: CertReport

}   // end: namespace WindowsHelloDemo

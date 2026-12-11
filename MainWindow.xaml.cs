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


using System.Windows;
using System.Windows.Interop;

namespace WindowsHelloDemo
{
    /// <summary>
    /// interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>
        /// created on: 01.12.26
        /// last edit: 11.12.26
        /// </summary>
        Version version = new Version( "0.7.1" );

        readonly WindowsHello hello = new WindowsHello( );
        readonly CancellationTokenSource closing = new CancellationTokenSource( );
        Task? trustRun;           // chapter 3d while it runs: closing waits for it, so that the trust is removed
        bool closeAfterTrust;
        readonly HelloSignIn signIn;
        readonly System.Windows.Threading.DispatcherTimer timer = new System.Windows.Threading.DispatcherTimer( );
        SignInKind shown = SignInKind.None;
        bool recordingFocus;      // chapter 10: one focus recording at a time
        bool recordingEvents;     // chapter 11: one event recording at a time

        /// <summary>
        /// standard constructor
        /// </summary>
        public MainWindow( )
        {
            InitializeComponent();
            Height = Math.Min( Height, SystemParameters.WorkArea.Height );

            signIn = new HelloSignIn( hello, System.IO.Path.Combine(
                Environment.GetFolderPath( Environment.SpecialFolder.LocalApplicationData ), "Windows-Hello-Demo", "key.pub" ) );
            Microsoft.Win32.SystemEvents.SessionSwitch += SessionSwitched;
            timer.Interval = TimeSpan.FromMilliseconds( 200 );
            timer.Tick += ( s, e ) => ShowState( );
            timer.Start( );

            Display( "Init ... ok" );
            Display( $"Windows-Hello-Demo {version}, App {App.version}, WindowsHello {WindowsHello.version}, HelloSignIn {HelloSignIn.version}, SignatureCheck {SignatureCheck.version}, TestSigning {TestSigning.version}, TestAuthority {TestAuthority.version}, TestCatalog {TestCatalog.version}, DumpCheck {DumpCheck.version}, PerfShared {PerfShared.version}, PerfCheck {PerfCheck.version}, CertReport {CertReport.version}, VerifierReport {VerifierReport.version}, PackageCheck {PackageCheck.version}, ManifestReader {ManifestReader.version}, UiTree {UiTree.version}, EventWatch {EventWatch.version}, ShaderCheck {ShaderCheck.version}, D3D12Check {D3D12Check.version}" );
            ( int leftRoots, int leftLeaves ) = TestAuthority.Leftovers( );
            if ( leftRoots + leftLeaves > 0 )
                Display( $"Left over from chapter 3d: {leftRoots} test CA in CurrentUser\\Root, {leftLeaves} certificates; 3d or Delete removes them ( log: {TestAuthority.TrustLogFile} )." );

        }   // end: public MainWindow

        /// <summary>
        /// handler function -> Window_Closing
        /// </summary>
        /// <param name="sender">triggering UI-element</param>
        /// <param name="e">send parameter from it</param>
        private void Window_Closing( object? sender, System.ComponentModel.CancelEventArgs e )
        {
            if ( trustRun != null && !trustRun.IsCompleted )
            {   // chapter 3d runs: stop its waiting, close only after the trust was removed ( Windows asks )
                e.Cancel = true;
                closeAfterTrust = true;
                closing.Cancel( );
                Display( "Closing after chapter 3d has removed the trust ( Windows asks ) ..." );
                return;
            }   // end: chapter 3d runs
            Microsoft.Win32.SystemEvents.SessionSwitch -= SessionSwitched;
            timer.Stop( );
            signIn.SignOut( );
            closing.Cancel( );

        }   // end: private void Window_Closing

        /// <summary>
        /// handler function -> MenuItem
        /// used for exit routines
        /// </summary>
        /// <param name="sender">triggering UI-element</param>
        /// <param name="e">send parameter from it</param>
        private void MenuQuit_Click( object sender, RoutedEventArgs e )
        {
            this.Close();

        }   // end: MenuQuit_Click

        // ---------------------------------------------     Hello sign-in

        /// <summary>
        /// Windows what locked or the user switched: sign out
        /// </summary>
        private void SessionSwitched( object sender, Microsoft.Win32.SessionSwitchEventArgs e )
        {
            if ( e.Reason != Microsoft.Win32.SessionSwitchReason.SessionLock
                && e.Reason != Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect
                && e.Reason != Microsoft.Win32.SessionSwitchReason.RemoteDisconnect )
                return;
            Dispatcher.BeginInvoke( ( ) =>
            {
                if ( signIn.Kind == SignInKind.None )
                    return;
                signIn.SignOut( );
                Display( "Windows locked: signed out." );
            } );

        }   // end: SessionSwitched

        private async void MenuV1_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) => ShowAnswer( "Variant 1",
                await signIn.Confirm( new WindowInteropHelper( this ).Handle, closing.Token ) ) );

        }   // end: MenuV1_Click

        private async void MenuV2Create_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) => ShowAnswer( "Variant 2, create", await signIn.CreateKey( closing.Token ) ) );

        }   // end: MenuV2Create_Click

        private async void MenuV2_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) => ShowAnswer( "Variant 2", await signIn.SignInWithKey( closing.Token ) ) );

        }   // end: MenuV2_Click

        private async void MenuV2Delete_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) => ShowAnswer( "Variant 2, delete", await signIn.DeleteKey( closing.Token ) ) );

        }   // end: MenuV2Delete_Click

        private async void MenuV3_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) => ShowAnswer( "Variant 3", await signIn.StartSession(
                new WindowInteropHelper( this ).Handle, TimeSpan.FromSeconds( 60 ), closing.Token ) ) );

        }   // end: MenuV3_Click

        private void MenuContent_Click( object sender, RoutedEventArgs e )
        {
            if ( signIn.Kind == SignInKind.None )
                Display( "Content hidden: nobody is signed in." );
            else
                Display( $"Content for signed-in users ( {Description( )} )." );

        }   // end: MenuContent_Click

        private async void MenuStatus_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
                Display( $"Status: {Description( )}, keys possible: {( await signIn.KeysSupported( ) ? "yes" : "no" )}" ) );

        }   // end: MenuStatus_Click

        private void MenuSignOut_Click( object sender, RoutedEventArgs e )
        {
            signIn.SignOut( );
            Display( "Signed out." );
            ShowState( );

        }   // end: MenuSignOut_Click

        /// <summary>
        /// shows the answer and then the real state
        /// </summary>
        private void ShowAnswer( string what, HelloAnswer answer )
        {
            Display( $"{what}: {answer.Text}. State: {Description( )}" );

        }   // end: ShowAnswer

        /// <summary>
        /// state in the status line; reacts at once when a session expires: content hidden, message, menu
        /// </summary>
        private void ShowState( )
        {
            SignInKind kind = signIn.Kind;
            int question = signIn.QuestionSeconds;
            int session = signIn.SessionSeconds;
            textStatus.Text = question > 0 ? $"Windows Hello asks: please confirm, {question} s left"
                : session > 0 ? $"{Description( )}, {session} s left" : Description( );
            statusBorder.Background = question > 0 || ( session > 0 && session <= 10 ) ? System.Windows.Media.Brushes.Orange
                : kind == SignInKind.None ? System.Windows.Media.Brushes.LightGray : System.Windows.Media.Brushes.LightGreen;
            contentBorder.Visibility = kind == SignInKind.None ? Visibility.Collapsed : Visibility.Visible;
            menuContent.IsEnabled = kind != SignInKind.None;
            menuSignOut.IsEnabled = kind != SignInKind.None;
            if ( shown == SignInKind.Session && kind == SignInKind.None && signIn.Expired )
                Display( "Session expired: signed out, content hidden." );
            shown = kind;

        }   // end: ShowState

        private string Description( )
        {
            SignInKind kind = signIn.Kind;
            return ( kind switch
            {   // state in words
                SignInKind.Confirmation => "signed in with confirmation",
                SignInKind.Key => "signed in with key",
                SignInKind.Session => "signed in for a session",
                _ => "not signed in"
            } );   // end: state in words

        }   // end: Description

        // ---------------------------------------------     Windows Hello

        /// <summary>
        /// handler function -> only reads, does not ask
        /// </summary>
        private async void MenuAvailable_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                HelloAnswer answer = await hello.Available( );
                Display( "Windows Hello: " + answer.Text );
            } );

        }   // end: MenuAvailable_Click

        /// <summary>
        /// handler function -> question with 60 s
        /// </summary>
        private async void MenuAsk_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) => await Ask( "Demo: please confirm.", 60 ) );

        }   // end: MenuAsk_Click

        /// <summary>
        /// handler function -> question with 10 s, to try the time limit
        /// </summary>
        private async void MenuShort_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) => await Ask( "Demo time limit: do nothing for 10 s.", 10 ) );

        }   // end: MenuShort_Click

        /// <summary>
        /// handler function -> the text appears only after confirmation
        /// </summary>
        private async void MenuProtected_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                if ( await Ask( "Demo: show protected text.", 60 ) )
                    Display( "Protected text: this line exists only after the confirmation." );
                else
                    Display( "Protected text stays hidden." );
            } );

        }   // end: MenuProtected_Click

        /// <summary>
        /// asks Windows Hello and shows the answer
        /// </summary>
        /// <returns>true only if confirmed</returns>
        private async Task<bool> Ask( string reason, int seconds )
        {
            IntPtr window = new WindowInteropHelper( this ).Handle;
            HelloAnswer answer = await hello.Ask( window, reason, TimeSpan.FromSeconds( seconds ), closing.Token );
            Display( $"Answer: {answer.Text}, let pass: {( answer.Confirmed ? "yes" : "no" )}" );
            return ( answer.Confirmed );

        }   // end: Ask

        // ---------------------------------------------     Windows SDK

        /// <summary>
        /// handler function -> chapter 3: checks the signature of a chosen file, signtool checks it as well
        /// </summary>
        private async void MenuSignature_Click( object sender, RoutedEventArgs e )
        {
            await CheckChosenFile( false );

        }   // end: MenuSignature_Click

        /// <summary>
        /// handler function -> chapter 3b: as chapter 3, with the revocation of the whole chain, fetched from the internet
        /// </summary>
        private async void MenuSignatureOnline_Click( object sender, RoutedEventArgs e )
        {
            await CheckChosenFile( true );

        }   // end: MenuSignatureOnline_Click

        /// <summary>
        /// chapters 3 and 3b: a file from the dialog, the own check ( online or only stored data ), then signtool
        /// </summary>
        private async Task CheckChosenFile( bool online )
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = online ? "Check signature online, with revocation: choose a file" : "Check signature: choose a file",
                Filter = "Programs and libraries|*.exe;*.dll;*.sys;*.msi;*.cat|All files|*.*"
            };
            if ( dialog.ShowDialog( this ) != true )
                return;
            string file = dialog.FileName;
            await Execute( async ( ) =>
            {
                SignatureResult result = await Task.Run( ( ) => SignatureCheck.Check( file, online ) );
                Display( SignatureCheck.Describe( file, result ) );
                SignToolAnswer tool = await Task.Run( ( ) => SignatureCheck.RunSignTool( file ) );
                Display( "signtool: " + tool.Text );
            } );

        }   // end: Task CheckChosenFile

        /// <summary>
        /// handler function -> chapter 3c: signs a copy of this program with the test certificate and checks it
        /// </summary>
        private async void MenuSignCopy_Click( object sender, RoutedEventArgs e )
        {
            string? program = TestSigning.OwnProgram( );
            if ( program == null )
            {   // e.g. only the DLL was copied
                Display( $"Not signed: no program file next to the program ( {AppContext.BaseDirectory} )." );
                return;
            }   // end: e.g. only the DLL was copied
            await Execute( async ( ) =>
            {
                Display( "Signing a copy of this program with the test certificate ..." );
                SigningReport report = await Task.Run( ( ) => TestSigning.SignCopy( program ) );
                foreach ( string line in TestSigning.Describe( report ) )
                    Display( line );
            } );

        }   // end: MenuSignCopy_Click

        /// <summary>
        /// handler function -> chapter 3d: after the finger, a test CA is trusted for a moment ( Windows asks, logged ), six
        /// copies of this program signed by it are checked, the trust is removed again ( Windows asks again )
        /// </summary>
        private async void MenuTrustCa_Click( object sender, RoutedEventArgs e )
        {
            string? program = TestSigning.OwnProgram( );
            if ( program == null )
            {   // e.g. only the DLL was copied
                Display( $"Not started: no program file next to the program ( {AppContext.BaseDirectory} )." );
                return;
            }   // end: e.g. only the DLL was copied
            await Execute( async ( ) =>
            {
                if ( !await Ask( "Trust a test CA for about two minutes ( CurrentUser\\Root, logged )?", 60 ) || closing.IsCancellationRequested )
                {   // without the finger nothing is trusted, nor when the window is closing
                    Display( "Nothing trusted." );
                    return;
                }   // end: without the finger nothing is trusted, nor when the window is closing
                TrustOptions options = new TrustOptions( TestSigning.TimestampServer, TimeSpan.FromSeconds( 90 ) );
                Task<TrustReport> run = Task.Run( ( ) => TestAuthority.Run( program,
                    options, line => Dispatcher.BeginInvoke( ( ) => Display( line ) ), closing.Token ) );
                trustRun = run;
                TrustReport report = await run;
                foreach ( string line in TestAuthority.Describe( report ) )
                    Display( line );
            } );
            trustRun = null;
            if ( closeAfterTrust )
                Close( );   // the window was asked to close while 3d ran

        }   // end: MenuTrustCa_Click

        /// <summary>
        /// handler function -> chapter 3e: signs a copy of this program with the test certificate and a time stamp of
        /// TimestampServer ( internet: only the hash of the signature goes there ) and checks it
        /// </summary>
        private async void MenuSignStamp_Click( object sender, RoutedEventArgs e )
        {
            string? program = TestSigning.OwnProgram( );
            if ( program == null )
            {   // e.g. only the DLL was copied
                Display( $"Not signed: no program file next to the program ( {AppContext.BaseDirectory} )." );
                return;
            }   // end: e.g. only the DLL was copied
            await Execute( async ( ) =>
            {
                Display( $"Signing a copy of this program with the test certificate and a time stamp of {TestSigning.TimestampServer} ..." );
                SigningReport report = await Task.Run( ( ) => TestSigning.SignCopy( program, TestSigning.TimestampServer ) );
                foreach ( string line in TestSigning.Describe( report ) )
                    Display( line );
            } );

        }   // end: MenuSignStamp_Click

        /// <summary>
        /// handler function -> chapter 3f: builds a catalog over this program, signs it with the test certificate and checks
        /// the files against it
        /// </summary>
        private async void MenuCatalog_Click( object sender, RoutedEventArgs e )
        {
            string? program = TestSigning.OwnProgram( );
            if ( program == null )
            {   // e.g. only the DLL was copied
                Display( $"No catalog: no program file next to the program ( {AppContext.BaseDirectory} )." );
                return;
            }   // end: e.g. only the DLL was copied
            await Execute( async ( ) =>
            {
                Display( "Building a catalog over this program and signing it with the test certificate ..." );
                CatalogReport report = await Task.Run( ( ) => TestCatalog.BuildAndCheck( program ) );
                foreach ( string line in TestCatalog.Describe( report ) )
                    Display( line );
            } );

        }   // end: MenuCatalog_Click

        /// <summary>
        /// handler function -> chapter 3c: removes the test certificate, its key, the signed copies and the catalog of 3f
        /// </summary>
        private async void MenuSignDelete_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                ( int removed, string note ) = await Task.Run( ( ) => TestSigning.Delete( ) );
                Display( $"Test certificate: {removed} removed with its key ( {note} )." );
                ( int copies, string copyNote ) = await Task.Run( ( ) => TestSigning.DeleteCopies( ) );
                Display( $"Signed copies: {copies} removed ( {copyNote} )." );
                ( int catalogFiles, string catalogNote ) = await Task.Run( ( ) => TestCatalog.Delete( ) );
                Display( $"Catalog: {catalogFiles} files removed ( {catalogNote} )." );
                ( int authority, string authorityNote ) = await Task.Run( ( ) => TestAuthority.RemoveLeftovers( ) );
                Display( $"Left over from 3d: {authority} removed ( {authorityNote} )." );
            } );

        }   // end: MenuSignDelete_Click

        /// <summary>
        /// handler function -> chapter 4: dump of this program, cdb and ClrMD look into it, the dump is deleted
        /// </summary>
        private async void MenuDebugger_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                Display( "Writing a dump of this program, cdb and ClrMD look into it ..." );
                DumpReport report = await Task.Run( ( ) => DumpCheck.Run( TimeSpan.FromMinutes( 5 ) ) );
                foreach ( string line in DumpCheck.Describe( report ) )
                    Display( line );
            } );

        }   // end: MenuDebugger_Click

        /// <summary>
        /// handler function -> chapter 4 with the symbol server of Microsoft: as above, cdb may load symbol files into the cache
        /// </summary>
        private async void MenuDebuggerSymbols_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                Display( $"Writing a dump of this program, cdb looks into it with the symbol server {DumpCheck.SymbolServerUrl} ( cache {DumpCheck.SymbolCache} ), then ClrMD ..." );
                DumpReport report = await Task.Run( ( ) => DumpCheck.Run( TimeSpan.FromMinutes( 5 ), true ) );
                foreach ( string line in DumpCheck.Describe( report ) )
                    Display( line );
            } );

        }   // end: MenuDebuggerSymbols_Click

        /// <summary>
        /// handler function -> chapter 4: deletes the symbol cache
        /// </summary>
        private async void MenuSymbolDelete_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                ( int files, long bytes, bool counted, string note ) = await Task.Run( ( ) => DumpCheck.DeleteSymbolCache( ) );
                Display( counted
                    ? $"Symbol cache {DumpCheck.SymbolCache}: {files} files ( {bytes / 1024.0 / 1024.0:F1} MB ) deleted, {note}."
                    : $"Symbol cache {DumpCheck.SymbolCache}: deleted files not counted, {note}." );
            } );

        }   // end: MenuSymbolDelete_Click

        /// <summary>
        /// handler function -> chapter 5: after the finger, WprHelper records only the events of this demo with administrator
        /// rights ( Windows asks ), the demo sends them around a small work and shows what came back
        /// </summary>
        private async void MenuRecord_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                Display( "Chapter 5 records only the events of this demo for about a second. wpr needs administrator rights for that: first your finger, then Windows asks for WprHelper." );
                if ( !await Ask( "Record the events of the demo with administrator rights ( wpr )?", 60 ) || closing.IsCancellationRequested )
                {   // without the finger nothing gets administrator rights, nor when the window is closing
                    Display( "Nothing recorded." );
                    return;
                }   // end: without the finger nothing gets administrator rights
                PerfReport report = await PerfCheck.Run( async ( ) => ( await hello.Available( ) ).Text, closing.Token );
                foreach ( string line in PerfCheck.Describe( report ) )
                    Display( line );
            } );

        }   // end: MenuRecord_Click

        /// <summary>
        /// handler function -> chapter 6: a report of the App Certification Kit from the dialog, explained in words
        /// </summary>
        private async void MenuCertExplain_Click( object sender, RoutedEventArgs e )
        {
            string? file = ChooseReport( "Explain: choose a report of the App Certification Kit" );
            if ( file == null )
                return;
            await Execute( async ( ) =>
            {
                CertReportContent report = await Task.Run( ( ) => CertReport.Read( file ) );
                foreach ( string line in CertReport.Describe( report ) )
                    Display( line );
            } );

        }   // end: MenuCertExplain_Click

        /// <summary>
        /// handler function -> chapter 6: two reports from the dialog, before and after a change, only the tests that changed
        /// </summary>
        private async void MenuCertCompare_Click( object sender, RoutedEventArgs e )
        {
            string? before = ChooseReport( "Compare: choose the report BEFORE the change" );
            if ( before == null )
                return;
            string? after = ChooseReport( "Compare: choose the report AFTER the change" );
            if ( after == null )
                return;
            await Execute( async ( ) =>
            {
                CertReportContent old = await Task.Run( ( ) => CertReport.Read( before ) );
                CertReportContent now = await Task.Run( ( ) => CertReport.Read( after ) );
                foreach ( string line in CertReport.DescribeChanges( old, now ) )
                    Display( line );
            } );

        }   // end: MenuCertCompare_Click

        /// <summary>
        /// handler function -> chapter 7: for which programs the Application Verifier is switched on, the keys it left and
        /// its logs; only reading
        /// </summary>
        private async void MenuVerifierSettings_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                VerifierSettings settings = await Task.Run( ( ) => VerifierReport.Settings( VerifierReport.ReadRegistry( ), VerifierReport.LogFolder( ) ) );
                foreach ( string line in VerifierReport.DescribeSettings( settings ) )
                    Display( line );
            } );

        }   // end: MenuVerifierSettings_Click

        /// <summary>
        /// handler function -> chapter 7: a log of the Application Verifier as XML from the dialog, explained in words
        /// </summary>
        private async void MenuVerifierExplain_Click( object sender, RoutedEventArgs e )
        {
            string? file = ChooseFile( "Explain: choose a log of the Application Verifier ( XML )", "VerifierLogs",
                "Logs of the Application Verifier as XML|*.xml|All files|*.*" );
            if ( file == null )
                return;
            await Execute( async ( ) =>
            {
                VerifierLogContent log = await Task.Run( ( ) => VerifierReport.ReadLog( file ) );
                foreach ( string line in VerifierReport.DescribeLog( log ) )
                    Display( line );
            } );

        }   // end: MenuVerifierExplain_Click

        /// <summary>
        /// handler function -> chapter 8: an app package ( MSIX ) from the dialog: who made it, its rights, its signer, and
        /// every block of its content computed again; nothing is installed
        /// </summary>
        private async void MenuPackageCheck_Click( object sender, RoutedEventArgs e )
        {
            string? file = ChooseFile( "Check: choose an app package ( MSIX )", "SamplePackages",
                "App packages|*.msix;*.appx;*.msixbundle;*.appxbundle|All files|*.*" );
            if ( file == null )
                return;
            await Execute( async ( ) =>
            {
                PackageContent package = await Task.Run( ( ) => PackageCheck.Read( file ) );
                foreach ( string line in PackageCheck.Describe( package ) )
                    Display( line );
            } );

        }   // end: MenuPackageCheck_Click

        /// <summary>
        /// handler function -> chapter 9: the manifest embedded in this program, explained in words and as XML
        /// </summary>
        private async void MenuManifestOwn_Click( object sender, RoutedEventArgs e )
        {
            string? own = Environment.ProcessPath;
            if ( own == null )
            {   // cannot happen for a normal start
                Display( "Error: the path of this program is not known." );
                return;
            }   // end: cannot happen for a normal start
            await ShowManifest( own );

        }   // end: MenuManifestOwn_Click

        /// <summary>
        /// handler function -> chapter 9: the manifest of a program file from the dialog; the file is read as data, it does
        /// not run
        /// </summary>
        private async void MenuManifestFile_Click( object sender, RoutedEventArgs e )
        {
            string? file = ChooseFile( "Manifest: choose a program file ( exe or dll )", "",
                "Program files|*.exe;*.dll|All files|*.*" );
            if ( file == null )
                return;
            await ShowManifest( file );

        }   // end: MenuManifestFile_Click

        /// <summary>
        /// chapter 9: reads the manifests of the file and shows the words, then each manifest as XML
        /// </summary>
        private async Task ShowManifest( string file )
        {
            await Execute( async ( ) =>
            {
                ManifestContent content = await Task.Run( ( ) => ManifestReader.Read( file ) );
                foreach ( string line in ManifestReader.Describe( content ) )
                    Display( line );
                foreach ( ManifestResource manifest in content.Manifests )
                {   // the XML as stored
                    Display( $"XML of resource {manifest.Name}:" );
                    Display( ManifestReader.Text( manifest.Bytes ).TrimEnd( ) );
                }   // end: the XML as stored
            } );

        }   // end: Task ShowManifest

        /// <summary>
        /// handler function -> chapter 10: the element tree of this window as UI automation shows it, with the findings; read
        /// in a worker thread, because UI automation asks this window for every value; the menus stay usable meanwhile
        /// </summary>
        private async void MenuUiTree_Click( object sender, RoutedEventArgs e )
        {
            IntPtr handle = new WindowInteropHelper( this ).Handle;
            await Execute( async ( ) =>
            {
                List<UiNode> nodes = await Task.Run( ( ) => UiTree.Read( System.Windows.Automation.AutomationElement.FromHandle( handle ) ) );
                foreach ( string line in UiTree.Describe( nodes ) )
                    Display( line );
            }, false );

        }   // end: MenuUiTree_Click

        /// <summary>
        /// handler function -> chapter 10: for 10 s every change of the keyboard focus inside this program, like accevent;
        /// the menus stay usable, so that the focus can be moved through them; one recording at a time
        /// </summary>
        private async void MenuUiFocus_Click( object sender, RoutedEventArgs e )
        {
            if ( recordingFocus )
            {   // one recording at a time
                Display( "The focus is already being recorded." );
                return;
            }   // end: one recording at a time
            recordingFocus = true;
            menuUiFocus.IsEnabled = false;
            Display( "Recording the focus in this window for 10 s: move it with the mouse or the keyboard ( Alt, arrow keys, Tab ) ..." );
            await Execute( async ( ) =>
            {
                foreach ( string line in await UiTree.RecordFocus( Environment.ProcessId, TimeSpan.FromSeconds( 10 ), closing.Token ) )
                    Display( line );
            }, false );
            recordingFocus = false;
            menuUiFocus.IsEnabled = true;

        }   // end: MenuUiFocus_Click

        /// <summary>
        /// handler function -> chapter 10: starts inspect.exe of the Windows SDK; its manifest asks for uiAccess ( chapter 9 ),
        /// so it is started by the shell of Windows, which alone may start such a program
        /// </summary>
        private async void MenuUiInspect_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                string? inspect = SignatureCheck.SdkToolPath( "inspect.exe" );
                if ( inspect == null )
                {   // no SDK
                    Display( "inspect.exe was not found: it is part of the Windows SDK." );
                    return;
                }   // end: no SDK
                using System.Diagnostics.Process? started = await Task.Run( ( ) => System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo( inspect ) { UseShellExecute = true } ) );
                Display( $"Started: {inspect}{( started != null ? $" ( process {started.Id} )" : "" )}. Close it yourself when done." );
            }, false );

        }   // end: MenuUiInspect_Click

        /// <summary>
        /// handler function -> chapter 11: for 10 s the events of this program, read inside it with an EventListener: the own
        /// events, the exceptions and garbage collections of the .NET runtime; at the start the demo writes two own events,
        /// throws and catches one exception and asks for one garbage collection, so that each kind shows up; the menus stay
        /// usable meanwhile; one recording at a time
        /// </summary>
        private async void MenuEventsRecord_Click( object sender, RoutedEventArgs e )
        {
            if ( recordingEvents )
            {   // one recording at a time
                Display( "The events are already being recorded." );
                return;
            }   // end: one recording at a time
            recordingEvents = true;
            menuEventsRecord.IsEnabled = false;
            Display( "Recording the events of this program for 10 s ( the menus can be used meanwhile ) ..." );
            await Execute( async ( ) =>
            {
                foreach ( string line in await EventWatch.Record( TimeSpan.FromSeconds( 10 ), closing.Token, ( ) =>
                {   // one event of each kind
                    DemoEvents.Log.Step( 1, "chapter 11: recording started" );
                    try
                    {
                        throw new InvalidOperationException( "chapter 11: an exception on purpose, caught at once" );
                    }
                    catch ( InvalidOperationException )
                    {   // on purpose
                    }   // end: on purpose
                    GC.Collect( );
                    DemoEvents.Log.Step( 2, "chapter 11: exception and garbage collection done" );
                } ) )   // end: one event of each kind
                    Display( line );
            }, false );
            recordingEvents = false;
            menuEventsRecord.IsEnabled = true;

        }   // end: MenuEventsRecord_Click

        /// <summary>
        /// handler function -> chapter 11: where tracelog is, which event sessions this program can see, and how a session
        /// for the demo would be started ( that needs administrator rights; the demo starts none )
        /// </summary>
        private async void MenuEventsExplain_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                foreach ( string line in await EventWatch.Explain( closing.Token ) )
                    Display( line );
            } );

        }   // end: MenuEventsExplain_Click

        /// <summary>
        /// handler function -> chapter 12: fxc, dxc and their libraries ( version, signature ), the graphics card and WARP
        /// ( adapter, feature level, double precision ); in a worker thread
        /// </summary>
        private async void MenuDirectXTools_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                foreach ( string line in await Task.Run( ShaderCheck.ToolsAndDevices ) )
                    Display( line );
            } );

        }   // end: MenuDirectXTools_Click

        /// <summary>
        /// handler function -> chapter 12: the shader with fxc ( DXBC ) and dxc ( DXIL ), with precise, and a broken shader
        /// with both; in a worker thread
        /// </summary>
        private async void MenuDirectXCompile_Click( object sender, RoutedEventArgs e )
        {
            await Execute( async ( ) =>
            {
                foreach ( string line in await Task.Run( ( ) => ShaderCheck.CompileAll( ShaderCheck.Folder ) ) )
                    Display( line );
            } );

        }   // end: MenuDirectXCompile_Click

        /// <summary>
        /// handler function -> chapter 12: the shader with and without precise on the graphics card and on WARP over a million
        /// values, compared bit by bit with the CPU; in a worker thread
        /// </summary>
        private async void MenuDirectXRun_Click( object sender, RoutedEventArgs e )
        {
            Display( $"Running the shader over {ShaderCheck.Count} values on the graphics card and on WARP ..." );
            await Execute( async ( ) =>
            {
                foreach ( string line in await Task.Run( ( ) => ShaderCheck.RunAndCompare( ShaderCheck.Folder ) ) )
                    Display( line );
            } );

        }   // end: MenuDirectXRun_Click

        /// <summary>
        /// handler function -> chapter 12 with Direct3D 12: the shader in five forms ( DXBC and DXIL, with and without precise,
        /// -Gis ) on every graphics card and on WARP, compared bit by bit with the CPU; in a worker thread
        /// </summary>
        private async void MenuDirectX12_Click( object sender, RoutedEventArgs e )
        {
            Display( $"Running the shader on Direct3D 12 in {D3D12Check.Forms.Length} forms over {ShaderCheck.Count} values ..." );
            await Execute( async ( ) =>
            {
                foreach ( string line in await Task.Run( ( ) => D3D12Check.RunAll( ShaderCheck.Folder ) ) )
                    Display( line );
            } );

        }   // end: MenuDirectX12_Click

        /// <summary>
        /// chapter 6: a report from the file dialog; it starts in the folder CertReports next to the program ( the two
        /// reports of the measured runs ), if it is there; null when cancelled
        /// </summary>
        private string? ChooseReport( string title )
        {
            return ( ChooseFile( title, "CertReports", "Reports of the App Certification Kit|*.xml|All files|*.*" ) );

        }   // end: string? ChooseReport

        /// <summary>
        /// a file from the dialog; it starts in the folder of examples next to the program, if it is there; null when cancelled
        /// </summary>
        private string? ChooseFile( string title, string folder, string filter )
        {
            string examples = System.IO.Path.Combine( AppContext.BaseDirectory, folder );
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = title,
                Filter = filter
            };
            if ( System.IO.Directory.Exists( examples ) )
                dialog.InitialDirectory = examples;
            return ( dialog.ShowDialog( this ) == true ? dialog.FileName : null );

        }   // end: string? ChooseFile

        /// <summary>
        /// one place for all errors; disables the menus while an action is running
        /// </summary>
        private async Task Execute( Func<Task> helloCall, bool lockMenus = true )
        {
            if ( lockMenus )
            {   // the menus wait for the action ( chapter 10 keeps them: its focus recording needs them )
                menuHello.IsEnabled = false;
                menuSignIn.IsEnabled = false;
                menuSignatures.IsEnabled = false;
                menuDebug.IsEnabled = false;
                menuPerformance.IsEnabled = false;
                menuCertification.IsEnabled = false;
                menuVerifier.IsEnabled = false;
                menuPackage.IsEnabled = false;
                menuManifest.IsEnabled = false;
                menuUi.IsEnabled = false;
                menuEvents.IsEnabled = false;
                menuDirectX.IsEnabled = false;
            }   // end: the menus wait for the action
            try
            {
                await helloCall( );
            }
            catch ( Exception error )
            {   // show it, the program goes on
                Display( "Error: " + error.Message );
            }   // end: show it, the program goes on
            finally
            {
                if ( lockMenus )
                {   // free again
                    menuHello.IsEnabled = true;
                    menuSignIn.IsEnabled = true;
                    menuSignatures.IsEnabled = true;
                    menuDebug.IsEnabled = true;
                    menuPerformance.IsEnabled = true;
                    menuCertification.IsEnabled = true;
                    menuVerifier.IsEnabled = true;
                    menuPackage.IsEnabled = true;
                    menuManifest.IsEnabled = true;
                    menuUi.IsEnabled = true;
                    menuEvents.IsEnabled = true;
                    menuDirectX.IsEnabled = true;
                }   // end: free again
                ShowState( );
            }

        }   // end: Execute

        // ---------------------------------------------     helper functions

        /// <summary>
        /// helper function, writing array data into a string
        /// </summary>
        /// <param name="data">2d ragged array </param>
        /// <returns>the data as string</returns>
        public string ArrayToString( double[][] data, bool textWrap = false )
        {
            string text = "";

            foreach ( double[] dat in data )
            {
                text += $" [ {string.Join( "; ", dat )} ] ";
                if ( textWrap )
                    text += "\n";

            }
            text += "\n";
            return ( text );

        }   // end: ArrayToString

        /// <summary>
        /// helper function to write the text into the main window
        /// </summary>
        /// <param name="text">input string</param>
        public void Display( string? text )
        {
            if ( !Dispatcher.CheckAccess( ) )
            {   // called from a worker thread
                Dispatcher.BeginInvoke( ( ) => Display( text ) );
                return;
            }   // end: called from a worker thread
            if ( !string.IsNullOrEmpty( text ) )
                textBlock.Text += text + "\n";
            textScroll.ScrollToBottom();

        }   // end: Display

        /// <summary>
        /// helper function to write the text into the main window
        /// </summary>
        /// <param name="text">any-object-variant</param>
        private void Display( int obj )
        {
            Display( obj.ToString() );

        }   // end: Display

        // --------------------------------------


    }   // end: class MainWindow

}   // end: namespace WindowsHelloDemo

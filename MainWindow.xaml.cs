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
        /// last edit: 01.12.26
        /// </summary>
        Version version = new Version( "0.1.7" );

        readonly WindowsHello hello = new WindowsHello( );
        readonly CancellationTokenSource schliessen = new CancellationTokenSource( );
        readonly HelloAnmeldung anmeldung;
        readonly System.Windows.Threading.DispatcherTimer uhr = new System.Windows.Threading.DispatcherTimer( );
        AnmeldeArt gezeigt = AnmeldeArt.Keine;

        /// <summary>
        /// standard constructor
        /// </summary>
        public MainWindow( )
        {
            InitializeComponent();
            Height = Math.Min( Height, SystemParameters.WorkArea.Height );

            anmeldung = new HelloAnmeldung( hello, System.IO.Path.Combine(
                Environment.GetFolderPath( Environment.SpecialFolder.LocalApplicationData ), "Windows-Hello-Demo", "schluessel.pub" ) );
            Microsoft.Win32.SystemEvents.SessionSwitch += SitzungGewechselt;
            uhr.Interval = TimeSpan.FromMilliseconds( 200 );
            uhr.Tick += ( s, e ) => StandAnzeigen( );
            uhr.Start( );

            Display( "Init ... ok" );
            Display( $"Windows-Hello-Demo {version}, App {App.version}, WindowsHello {WindowsHello.version}, HelloAnmeldung {HelloAnmeldung.version}" );

        }   // end: public MainWindow

        /// <summary>
        /// handler function -> Window_Closing
        /// </summary>
        /// <param name="sender">triggering UI-element</param>
        /// <param name="e">send parameter from it</param>
        private void Window_Closing( object? sender, System.ComponentModel.CancelEventArgs e )
        {
            Microsoft.Win32.SystemEvents.SessionSwitch -= SitzungGewechselt;
            uhr.Stop( );
            anmeldung.Abmelden( );
            schliessen.Cancel( );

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

        // ---------------------------------------------     Hello-Anmeldung

        /// <summary>
        /// Windows wurde gesperrt oder der Nutzer gewechselt: abmelden
        /// </summary>
        private void SitzungGewechselt( object sender, Microsoft.Win32.SessionSwitchEventArgs e )
        {
            if ( e.Reason != Microsoft.Win32.SessionSwitchReason.SessionLock
                && e.Reason != Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect
                && e.Reason != Microsoft.Win32.SessionSwitchReason.RemoteDisconnect )
                return;
            Dispatcher.BeginInvoke( ( ) =>
            {
                if ( anmeldung.Art == AnmeldeArt.Keine )
                    return;
                anmeldung.Abmelden( );
                Display( "Windows gesperrt: abgemeldet." );
            } );

        }   // end: SitzungGewechselt

        private async void MenuV1_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) => Zeige( "Variante 1",
                await anmeldung.Bestaetigen( new WindowInteropHelper( this ).Handle, schliessen.Token ) ) );

        }   // end: MenuV1_Click

        private async void MenuV2Anlegen_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) => Zeige( "Variante 2, anlegen", await anmeldung.SchluesselAnlegen( schliessen.Token ) ) );

        }   // end: MenuV2Anlegen_Click

        private async void MenuV2_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) => Zeige( "Variante 2", await anmeldung.SchluesselAnmelden( schliessen.Token ) ) );

        }   // end: MenuV2_Click

        private async void MenuV2Loeschen_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) => Zeige( "Variante 2, löschen", await anmeldung.SchluesselLoeschen( schliessen.Token ) ) );

        }   // end: MenuV2Loeschen_Click

        private async void MenuV3_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) => Zeige( "Variante 3", await anmeldung.SitzungBeginnen(
                new WindowInteropHelper( this ).Handle, TimeSpan.FromSeconds( 60 ), schliessen.Token ) ) );

        }   // end: MenuV3_Click

        private void MenuInhalt_Click( object sender, RoutedEventArgs e )
        {
            if ( anmeldung.Art == AnmeldeArt.Keine )
                Display( "Inhalt verborgen: niemand ist angemeldet." );
            else
                Display( $"Inhalt für Angemeldete ( {Beschreibung( )} )." );

        }   // end: MenuInhalt_Click

        private async void MenuStatus_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) =>
                Display( $"Status: {Beschreibung( )}, Schlüssel möglich: {( await anmeldung.SchluesselMoeglich( ) ? "ja" : "nein" )}" ) );

        }   // end: MenuStatus_Click

        private void MenuAbmelden_Click( object sender, RoutedEventArgs e )
        {
            anmeldung.Abmelden( );
            Display( "Abgemeldet." );
            StandAnzeigen( );

        }   // end: MenuAbmelden_Click

        /// <summary>
        /// zeigt die Antwort und danach den wirklichen Stand
        /// </summary>
        private void Zeige( string was, HelloAntwort antwort )
        {
            Display( $"{was}: {antwort.Text}. Stand: {Beschreibung( )}" );

        }   // end: Zeige

        /// <summary>
        /// Stand in der Statuszeile; bei Ablauf wird sofort reagiert: Inhalt weg, Meldung, Menue
        /// </summary>
        private void StandAnzeigen( )
        {
            AnmeldeArt art = anmeldung.Art;
            textStatus.Text = Beschreibung( );
            statusRahmen.Background = art == AnmeldeArt.Keine ? System.Windows.Media.Brushes.LightGray : System.Windows.Media.Brushes.LightGreen;
            inhaltRahmen.Visibility = art == AnmeldeArt.Keine ? Visibility.Collapsed : Visibility.Visible;
            menuInhalt.IsEnabled = art != AnmeldeArt.Keine;
            menuAbmelden.IsEnabled = art != AnmeldeArt.Keine;
            if ( gezeigt == AnmeldeArt.Sitzung && art == AnmeldeArt.Keine && anmeldung.Abgelaufen )
                Display( "Sitzung abgelaufen: abgemeldet, Inhalt verborgen." );
            gezeigt = art;

        }   // end: StandAnzeigen

        private string Beschreibung( )
        {
            AnmeldeArt art = anmeldung.Art;
            return ( art switch
            {   // Stand in Worten
                AnmeldeArt.Bestaetigung => "angemeldet mit Bestätigung",
                AnmeldeArt.Schluessel => "angemeldet mit Schlüssel",
                AnmeldeArt.Sitzung => "angemeldet für eine Sitzung",
                _ => "nicht angemeldet"
            } );   // ende: Stand in Worten

        }   // end: Beschreibung

        // ---------------------------------------------     Windows Hello

        /// <summary>
        /// handler function -> liest nur, fragt nicht
        /// </summary>
        private async void MenuVerfuegbar_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) =>
            {
                HelloAntwort antwort = await hello.Verfuegbar( );
                Display( "Windows Hello: " + antwort.Text );
            } );

        }   // end: MenuVerfuegbar_Click

        /// <summary>
        /// handler function -> Abfrage mit 60 s
        /// </summary>
        private async void MenuFragen_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) => await Fragen( "Demo: Bitte bestätigen.", 60 ) );

        }   // end: MenuFragen_Click

        /// <summary>
        /// handler function -> Abfrage mit 10 s, zum Ausprobieren des Zeitlimits
        /// </summary>
        private async void MenuKurz_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) => await Fragen( "Demo Zeitlimit: 10 s nichts tun.", 10 ) );

        }   // end: MenuKurz_Click

        /// <summary>
        /// handler function -> der Text erscheint nur nach Bestaetigung
        /// </summary>
        private async void MenuGeschuetzt_Click( object sender, RoutedEventArgs e )
        {
            await Ausfuehren( async ( ) =>
            {
                if ( await Fragen( "Demo: geschützten Text zeigen.", 60 ) )
                    Display( "Geschützter Text: Diese Zeile gibt es nur nach der Bestätigung." );
                else
                    Display( "Geschützter Text bleibt verborgen." );
            } );

        }   // end: MenuGeschuetzt_Click

        /// <summary>
        /// fragt Windows Hello und zeigt die Antwort
        /// </summary>
        /// <returns>true nur bei Bestaetigung</returns>
        private async Task<bool> Fragen( string grund, int sekunden )
        {
            IntPtr fenster = new WindowInteropHelper( this ).Handle;
            HelloAntwort antwort = await hello.Fragen( fenster, grund, TimeSpan.FromSeconds( sekunden ), schliessen.Token );
            Display( $"Antwort: {antwort.Text}, durchgelassen: {( antwort.Bestaetigt ? "ja" : "nein" )}" );
            return ( antwort.Bestaetigt );

        }   // end: Fragen

        /// <summary>
        /// eine Stelle fuer alle Fehler; sperrt die Punkte, solange eine Aktion laeuft
        /// </summary>
        private async Task Ausfuehren( Func<Task> helloCall)
        {
            menuHello.IsEnabled = false;
            menuAnmeldung.IsEnabled = false;
            try
            {
                await helloCall( );
            }
            catch ( Exception fehler )
            {   // anzeigen, Programm laeuft weiter
                Display( "Fehler: " + fehler.Message );
            }   // ende: anzeigen, Programm laeuft weiter
            finally
            {
                menuHello.IsEnabled = true;
                menuAnmeldung.IsEnabled = true;
                StandAnzeigen( );
            }

        }   // end: Ausfuehren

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

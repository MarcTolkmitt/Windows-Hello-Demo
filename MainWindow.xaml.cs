/* ====================================================================
   Licensed to the Apache Software Foundation (ASF) under one or more
   contributor license agreements.  See the NOTICE file distributed with
   this work for Additional information regarding copyright ownership.
   The ASF licenses this file to You under the Apache License, Version 2.0
   (the "License"); you may not use this file except in compliance with
   the License.  You may obtain a copy of the License at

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
        Version version = new Version( "0.1.3" );

        readonly WindowsHello hello = new WindowsHello( );
        readonly CancellationTokenSource schliessen = new CancellationTokenSource( );

        /// <summary>
        /// standard constructor
        /// </summary>
        public MainWindow( )
        {
            InitializeComponent();
            Height = Math.Min( Height, SystemParameters.WorkArea.Height );

            Display( "Init ... ok" );
            Display( $"Windows-Hello-Demo {version}, App {App.version}, WindowsHello {WindowsHello.version}" );

        }   // end: public MainWindow

        /// <summary>
        /// handler function -> Window_Closing
        /// </summary>
        /// <param name="sender">triggering UI-element</param>
        /// <param name="e">send parameter from it</param>
        private void Window_Closing( object? sender, System.ComponentModel.CancelEventArgs e )
        {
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
        private async Task Ausfuehren( Func<Task> aktion )
        {
            menuHello.IsEnabled = false;
            try
            {
                await aktion( );
            }
            catch ( Exception fehler )
            {   // anzeigen, Programm laeuft weiter
                Display( "Fehler: " + fehler.Message );
            }   // ende: anzeigen, Programm laeuft weiter
            finally
            {
                menuHello.IsEnabled = true;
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

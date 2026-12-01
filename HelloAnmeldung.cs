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
using System.Security.Cryptography;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;

namespace WindowsHelloDemo
{
    /// <summary>
    /// Varianten der Anmeldung.
    /// </summary>
    public enum AnmeldeArt
    {
        /// <summary>niemand ist angemeldet</summary>
        Keine,
        /// <summary>Variante 1: Hello bestaetigt, gilt bis zum Abmelden</summary>
        Bestaetigung,
        /// <summary>Variante 2: Hello signiert eine Zufallsaufgabe</summary>
        Schluessel,
        /// <summary>Variante 3: wie 1, laeuft von selbst ab</summary>
        Sitzung
    }   // Ende: AnmeldeArt

    /// <summary>
    /// Anmeldung am Programm mit Windows Hello in drei Varianten. Ohne Oberflaeche.
    /// Jeder Versuch meldet zuerst ab: ein misslungener Versuch laesst nie eine alte Anmeldung stehen.
    /// Grenze: Die Anmeldung gilt nur in diesem Programm. Wer dessen Dateien aendern darf, kann sie umgehen.
    /// Erstellt:       01.12.26.
    /// Letzter Edit :  01.12.26.
    /// </summary>
    public sealed class HelloAnmeldung
    {
        /// <summary>Version der Klasse</summary>
        public static readonly string version = "0.1.2";

        const string schluesselName = "Windows-Hello-Demo";

        readonly WindowsHello hello;
        readonly string datei;
        AnmeldeArt art = AnmeldeArt.Keine;
        long ablauf = long.MaxValue;

        /// <summary>
        /// Standardkonstruktor
        /// </summary>
        /// <param name="hello">Abfrage fuer die Varianten 1 und 3</param>
        /// <param name="datei">Ablage des oeffentlichen Schluessels ( kein Geheimnis )</param>
        public HelloAnmeldung( WindowsHello hello, string datei )
        {
            this.hello = hello;
            this.datei = datei;
        }   // Ende: HelloAnmeldung

        /// <summary>
        /// Wer ist angemeldet? Eine abgelaufene Sitzung gilt als abgemeldet.
        /// </summary>
        public AnmeldeArt Art
        {
            get
            {
                if ( Environment.TickCount64 >= ablauf )
                {   // Sitzung abgelaufen
                    Abmelden( );
                    Abgelaufen = true;
                }   // ende: Sitzung abgelaufen
                return ( art );
            }
        }   // Ende: AnmeldeArt Art

        /// <summary>
        /// true, wenn die letzte Sitzung von selbst abgelaufen ist ( bis zum naechsten Abmelden oder Versuch ).
        /// </summary>
        public bool Abgelaufen { get; private set; }

        /// <summary>
        /// Meldet ab.
        /// </summary>
        public void Abmelden( )
        {
            art = AnmeldeArt.Keine;
            ablauf = long.MaxValue;
            Abgelaufen = false;
        }   // Ende: void Abmelden

        /// <summary>
        /// Variante 1: Bestaetigung.
        /// </summary>
        public async Task<HelloAntwort> Bestaetigen( IntPtr fenster, CancellationToken abbruch )
        {
            Abmelden( );
            HelloAntwort antwort = await hello.Fragen( fenster, "Anmeldung an der Windows-Hello-Demo", TimeSpan.FromSeconds( 60 ), abbruch );
            if ( antwort.Bestaetigt )
                art = AnmeldeArt.Bestaetigung;
            return ( antwort );
        }   // Ende: Task Bestaetigen

        /// <summary>
        /// Variante 3: Sitzung mit Ablauf.
        /// </summary>
        public async Task<HelloAntwort> SitzungBeginnen( IntPtr fenster, TimeSpan dauer, CancellationToken abbruch )
        {
            Abmelden( );
            HelloAntwort antwort = await hello.Fragen( fenster, $"Anmeldung für {dauer.TotalSeconds:0} s", TimeSpan.FromSeconds( 60 ), abbruch );
            if ( antwort.Bestaetigt )
            {   // erst der Ablauf, dann die Art
                ablauf = Environment.TickCount64 + ( long ) dauer.TotalMilliseconds;
                art = AnmeldeArt.Sitzung;
            }   // ende: erst der Ablauf, dann die Art
            return ( antwort );
        }   // Ende: Task SitzungBeginnen

        /// <summary>
        /// Kann dieser Rechner Schluessel mit Hello anlegen?
        /// </summary>
        public async Task<bool> SchluesselMoeglich( )
        {
            return ( await KeyCredentialManager.IsSupportedAsync( ) );
        }   // Ende: Task SchluesselMoeglich

        /// <summary>
        /// Variante 2, Einrichten: Hello erzeugt ein Schluesselpaar; der oeffentliche Teil kommt in die Datei.
        /// Ein vorhandener Schluessel wird nicht ersetzt.
        /// </summary>
        public async Task<HelloAntwort> SchluesselAnlegen( CancellationToken abbruch )
        {
            Abmelden( );
            return ( await Geschuetzt( abbruch, async marke =>
            {
                if ( !await KeyCredentialManager.IsSupportedAsync( ) )
                    return ( new HelloAntwort( false, "Schlüssel mit Hello sind hier nicht möglich" ) );
                KeyCredentialRetrievalResult ergebnis = await KeyCredentialManager
                    .RequestCreateAsync( schluesselName, KeyCredentialCreationOption.FailIfExists ).AsTask( marke );
                if ( ergebnis.Status != KeyCredentialStatus.Success )
                    return ( new HelloAntwort( false, Worte( ergebnis.Status ) ) );
                CryptographicBuffer.CopyToByteArray( ergebnis.Credential.RetrievePublicKey( ), out byte[ ] schluessel );
                Directory.CreateDirectory( Path.GetDirectoryName( datei )! );
                File.WriteAllBytes( datei, schluessel );
                return ( new HelloAntwort( true, $"Schlüssel angelegt ( öffentlicher Teil {schluessel.Length} Byte )" ) );
            } ) );
        }   // Ende: Task SchluesselAnlegen

        /// <summary>
        /// Variante 2, Anmelden: Hello signiert eine neue Zufallsaufgabe, geprueft wird mit dem oeffentlichen Schluessel.
        /// </summary>
        public async Task<HelloAntwort> SchluesselAnmelden( CancellationToken abbruch )
        {
            Abmelden( );
            return ( await Geschuetzt( abbruch, async marke =>
            {
                if ( !File.Exists( datei ) )
                    return ( new HelloAntwort( false, "kein Schlüssel hinterlegt, zuerst anlegen" ) );
                KeyCredentialRetrievalResult ergebnis = await KeyCredentialManager.OpenAsync( schluesselName ).AsTask( marke );
                if ( ergebnis.Status != KeyCredentialStatus.Success )
                    return ( new HelloAntwort( false, Worte( ergebnis.Status ) ) );
                byte[ ] aufgabe = RandomNumberGenerator.GetBytes( 32 );
                KeyCredentialOperationResult antwort = await ergebnis.Credential
                    .RequestSignAsync( CryptographicBuffer.CreateFromByteArray( aufgabe ) ).AsTask( marke );
                if ( antwort.Status != KeyCredentialStatus.Success )
                    return ( new HelloAntwort( false, Worte( antwort.Status ) ) );
                CryptographicBuffer.CopyToByteArray( antwort.Result, out byte[ ] signatur );
                if ( !SignaturGueltig( File.ReadAllBytes( datei ), aufgabe, signatur ) )
                    return ( new HelloAntwort( false, "Signatur passt nicht zum hinterlegten Schlüssel" ) );
                art = AnmeldeArt.Schluessel;
                return ( new HelloAntwort( true, "Aufgabe signiert, Signatur gültig" ) );
            } ) );
        }   // Ende: Task SchluesselAnmelden

        /// <summary>
        /// Variante 2, Aufraeumen: entfernt den Schluessel aus Windows und die Datei.
        /// </summary>
        public async Task<HelloAntwort> SchluesselLoeschen( CancellationToken abbruch )
        {
            Abmelden( );
            return ( await Geschuetzt( abbruch, async marke =>
            {
                bool dateiWar = File.Exists( datei );
                KeyCredentialRetrievalResult ergebnis = await KeyCredentialManager.OpenAsync( schluesselName ).AsTask( marke );
                if ( ergebnis.Status == KeyCredentialStatus.Success )
                    await KeyCredentialManager.DeleteAsync( schluesselName ).AsTask( marke );
                else if ( ergebnis.Status != KeyCredentialStatus.NotFound )
                    return ( new HelloAntwort( false, Worte( ergebnis.Status ) ) );
                if ( dateiWar )
                    File.Delete( datei );
                return ( new HelloAntwort( true, ergebnis.Status == KeyCredentialStatus.Success ? "Schlüssel gelöscht"
                    : dateiWar ? "nur die Datei war da, gelöscht" : "es gab keinen Schlüssel" ) );
            } ) );
        }   // Ende: Task SchluesselLoeschen

        /// <summary>
        /// Prueft eine Signatur ( RSA, SHA-256, PKCS#1 ) mit dem oeffentlichen Schluessel.
        /// </summary>
        public static bool SignaturGueltig( byte[ ] schluessel, byte[ ] aufgabe, byte[ ] signatur )
        {
            try
            {
                using RSA rsa = RSA.Create( );
                rsa.ImportSubjectPublicKeyInfo( schluessel, out _ );
                return ( rsa.VerifyData( aufgabe, signatur, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1 ) );
            }
            catch ( CryptographicException )
            {   // unlesbarer Schluessel gilt als ungueltig
                return ( false );
            }   // ende: unlesbarer Schluessel gilt als ungueltig
        }   // Ende: bool SignaturGueltig

        /// <summary>
        /// Eine Stelle fuer Zeitlimit, Abbruch und Fehler: alle gelten als nicht bestaetigt.
        /// </summary>
        async Task<HelloAntwort> Geschuetzt( CancellationToken abbruch, Func<CancellationToken, Task<HelloAntwort>> aktion )
        {
            using CancellationTokenSource zeit = CancellationTokenSource.CreateLinkedTokenSource( abbruch );
            zeit.CancelAfter( TimeSpan.FromSeconds( 60 ) );
            try
            {
                return ( await aktion( zeit.Token ) );
            }
            catch ( OperationCanceledException )
            {   // Zeitlimit oder Schliessen
                Abmelden( );
                return ( new HelloAntwort( false, abbruch.IsCancellationRequested ? "vom Programm abgebrochen" : "Zeitlimit erreicht" ) );
            }   // ende: Zeitlimit oder Schliessen
            catch ( Exception fehler )
            {   // nie durchlassen
                Abmelden( );
                return ( new HelloAntwort( false, "Fehler: " + fehler.Message ) );
            }   // ende: nie durchlassen
        }   // Ende: Task Geschuetzt

        static string Worte( KeyCredentialStatus status )
        {
            return ( status switch
            {   // Status in Worten
                KeyCredentialStatus.NotFound => "kein Schlüssel vorhanden",
                KeyCredentialStatus.UserCanceled => "abgebrochen",
                KeyCredentialStatus.UserPrefersPassword => "Kennwort statt Hello gewählt",
                KeyCredentialStatus.CredentialAlreadyExists => "ein Schlüssel ist schon vorhanden",
                KeyCredentialStatus.SecurityDeviceLocked => "Sicherheitsgerät ist gesperrt",
                _ => "nicht gelungen ( " + status + " )"
            } );   // ende: Status in Worten
        }   // Ende: string Worte

    }   // Ende: HelloAnmeldung
}   // Ende: namespace WindowsHelloDemo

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

using Windows.Security.Credentials.UI;

namespace WindowsHelloDemo
{
    /// <summary>
    /// Antwort einer Abfrage: nur Bestaetigt == true laesst durch, Text erklaert jeden anderen Fall.
    /// </summary>
    public sealed record HelloAntwort( bool Bestaetigt, string Text );

    /// <summary>
    /// Fragt Windows Hello, ob der angemeldete Nutzer bestaetigt. Keine Oberflaeche, keine Meldungsfenster.
    /// Jeder Fall ausser 'Verified' ( Abbruch, Zeitlimit, Fehler, nicht verfuegbar ) gilt als nicht bestaetigt.
    /// Erstellt:       01.12.26.
    /// Letzter Edit :  01.12.26.
    /// </summary>
    public sealed class WindowsHello
    {
        /// <summary>Version der Klasse</summary>
        public static readonly string version = "0.1";

        // nur eine Abfrage zugleich
        readonly SemaphoreSlim sperre = new SemaphoreSlim( 1, 1 );

        /// <summary>
        /// Liest, ob Windows Hello auf diesem Rechner benutzt werden kann.
        /// </summary>
        public async Task<HelloAntwort> Verfuegbar( )
        {
            UserConsentVerifierAvailability lage = await UserConsentVerifier.CheckAvailabilityAsync( );
            return ( new HelloAntwort( lage == UserConsentVerifierAvailability.Available, lage switch
            {   // Lage in Worten
                UserConsentVerifierAvailability.Available => "verfügbar",
                UserConsentVerifierAvailability.DeviceNotPresent => "kein Gerät vorhanden",
                UserConsentVerifierAvailability.NotConfiguredForUser => "für dieses Konto nicht eingerichtet",
                UserConsentVerifierAvailability.DisabledByPolicy => "durch Richtlinie abgeschaltet",
                UserConsentVerifierAvailability.DeviceBusy => "Gerät ist beschäftigt",
                _ => "unbekannt ( " + ( int ) lage + " )"
            } ) );   // ende: Lage in Worten
        }   // Ende: Task Verfuegbar

        /// <summary>
        /// Fragt Windows Hello.
        /// </summary>
        /// <param name="fenster">Handle des Fensters, zu dem die Abfrage gehoert</param>
        /// <param name="grund">steht in der Abfrage: wofuer bestaetigt wird</param>
        /// <param name="limit">danach gilt die Abfrage als nicht bestaetigt</param>
        /// <param name="abbruch">bricht die Abfrage ab, z. B. beim Schliessen</param>
        public async Task<HelloAntwort> Fragen( IntPtr fenster, string grund, TimeSpan limit, CancellationToken abbruch = default )
        {
            if ( !await sperre.WaitAsync( 0, CancellationToken.None ) )
                return ( new HelloAntwort( false, "es läuft schon eine Abfrage" ) );
            using CancellationTokenSource zeit = CancellationTokenSource.CreateLinkedTokenSource( abbruch );
            try
            {
                zeit.CancelAfter( limit );
                UserConsentVerificationResult wert = await UserConsentVerifierInterop
                    .RequestVerificationForWindowAsync( fenster, grund ).AsTask( zeit.Token );
                return ( new HelloAntwort( wert == UserConsentVerificationResult.Verified, wert switch
                {   // Ergebnis in Worten
                    UserConsentVerificationResult.Verified => "bestätigt",
                    UserConsentVerificationResult.DeviceNotPresent => "kein Gerät vorhanden",
                    UserConsentVerificationResult.NotConfiguredForUser => "für dieses Konto nicht eingerichtet",
                    UserConsentVerificationResult.DisabledByPolicy => "durch Richtlinie abgeschaltet",
                    UserConsentVerificationResult.DeviceBusy => "Gerät ist beschäftigt",
                    UserConsentVerificationResult.RetriesExhausted => "zu viele Fehlversuche",
                    UserConsentVerificationResult.Canceled => "abgebrochen",
                    _ => "unbekannt ( " + ( int ) wert + " )"
                } ) );   // ende: Ergebnis in Worten
            }
            catch ( OperationCanceledException )
            {   // Zeitlimit oder Schliessen
                return ( new HelloAntwort( false, abbruch.IsCancellationRequested ? "vom Programm abgebrochen" : "Zeitlimit erreicht" ) );
            }   // ende: Zeitlimit oder Schliessen
            catch ( Exception fehler )
            {   // nie durchlassen
                return ( new HelloAntwort( false, "Fehler: " + fehler.Message ) );
            }   // ende: nie durchlassen
            finally
            {
                sperre.Release( );
            }
        }   // Ende: Task Fragen

    }   // Ende: WindowsHello
}   // Ende: namespace WindowsHelloDemo

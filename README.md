# Windows-Hello-Demo
A demo program for Windows Hello in C# ( WPF ), made from the template [EmptyWPFwithScroll](https://github.com/MarcTolkmitt/EmptyWPFwithScroll). It asks only with the real dialogs of Windows: no imitated dialog, no countdown. Trust comes from authenticity.

## 1. Hello-Anmeldung ( sign-in )

The menu 'Hello-Anmeldung' offers three variants. Every attempt signs out first, so a failed attempt never leaves an old sign-in behind. While somebody is signed in, the green area with the content is visible and the status line is green.

|Variant|What happens|What it proves|
|-|-|-|
|1: Bestätigung|Windows asks for confirmation ( `UserConsentVerifier` ).|Windows reports that the user confirmed. The program has to believe this answer.|
|2: Schlüssel|Once: Hello creates a key pair, the program keeps only the public key. Sign-in: Hello signs a new random challenge of 32 bytes, the program checks the signature ( RSA, SHA-256 ).|The holder of the private key signed this challenge. An old or foreign signature is refused.|
|3: Sitzung|Like variant 1, but it ends by itself after 60 s.|Like variant 1, limited in time.|

Signed out is: menu 'Abmelden', locking Windows, the end of the session in variant 3, every new attempt, deleting the key, closing the program.

Variant 2 creates a key in your Windows account and the file `%LOCALAPPDATA%\Windows-Hello-Demo\schluessel.pub` ( public key, no secret ). An existing key is not replaced; 'Schlüssel löschen' removes both.

**Only `Verified` or a valid signature lets pass.** Cancel, time limit ( 60 s ), any error or missing Hello counts as not confirmed.

**Limit:** the sign-in is valid inside this program only. Whoever may change the files of the program, or replace the public key, can get around it.

```c#
        readonly WindowsHello hello = new WindowsHello( );
        readonly CancellationTokenSource schliessen = new CancellationTokenSource( );
        readonly HelloAnmeldung anmeldung;

		anmeldung = new HelloAnmeldung( 
            hello, 
            System.IO.Path.Combine(
                Environment.GetFolderPath( 
                    Environment.SpecialFolder.LocalApplicationData ), 
            		"Windows-Hello-Demo", "schluessel.pub" ) );

```

The source class for the used Windows-Hello. You can see the adding of the key folder here.



```c#
            await Ausfuehren( async ( ) => Zeige( "Variante 1",
                await anmeldung.Bestaetigen( new WindowInteropHelper( this ).Handle, schliessen.Token ) ) );
```

An example of a call worked as a lambda function. 

```
        private async Task Ausfuehren( Func<Task> helloCall )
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
```

Here the given call the lambda function is done.

## 2. The menu 'Windows Hello'

The single question without a sign-in: is Hello available, ask for the finger ( 60 s ), ask with a time limit of 10 s, show a protected text only after confirmation.

## 3. Classes and requirements

- 'WindowsHello' 0.1: asks Windows Hello, no user interface of its own, one question at a time.
- 'HelloAnmeldung' 0.1.2: the three variants.
- 'MainWindow' 0.1.7 and 'App' 0.1: the demo. All versions are shown at the start.
- .NET 10, `net10.0-windows10.0.26100.0`. The Windows part comes from the package `Microsoft.Windows.SDK.NET.Ref`, which the .NET SDK fetches by itself.
- License: Apache 2.0, file `LICENSE`.

## Appendix

### Tests and what they are good for

State 01.12.2026, one computer ( Windows 11, fingerprint reader ). The tests are small programs kept outside of this repository; the DLL in the test folder was compared with the built one by its hash.

|What it checks and why|How|Result|
|-|-|-|
|signature check: right, old challenge, changed signature, foreign key, garbage or empty key file, empty signature|test program|7 of 7|
|sign-in without a key must fail and must not sign in|test program|2 of 2|
|end of the session: content and menu disappear, message appears ( session shortened to 2 s )|test program, state set from outside|6 of 6, including the start|
|locking signs out, unlocking does not|test program, event raised by hand|3 of 3|
|variants 1 and 3 with the finger, variant 3 cancelled, time limit|by hand|as expected|
|create the key, sign in, refuse a second key, delete|by hand|as expected|
|locking Windows while signed in ( variant 3 )|by hand|signed out|

Not tested: cancelling the sign-in of variant 2, closing the program while Hello asks, the end of the session after the real 60 s, a refused finger up to the end, the PIN instead of the finger, a computer without Hello.

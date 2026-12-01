# Windows-Hello-Demo
A demo program for Windows Hello in C# ( WPF ), made from the template [EmptyWPFwithScroll](https://github.com/MarcTolkmitt/EmptyWPFwithScroll). It asks only with the real dialogs of Windows: no imitated dialog and no countdown in a dialog. Trust comes from authenticity.

## 1. Hello sign-in ( Hello-Anmeldung )

The menu 'Hello sign-in' offers three variants. Every attempt signs out first, so a failed attempt never leaves an old sign-in behind. While somebody is signed in, the green area with the content is visible and the status line is green.

|Variant|What happens|What it proves|
|-|-|-|
|1: confirmation|Windows asks for confirmation ( `UserConsentVerifier` ).|Windows reports that the user confirmed. The program has to believe this answer.|
|2: key|Once: Hello creates a key pair, the program keeps only the public key. Sign-in: Hello signs a new random challenge of 32 bytes, the program checks the signature ( RSA, SHA-256 ).|The holder of the private key signed this challenge. An old or foreign signature is refused.|
|3: session|Like variant 1, but it ends by itself after 60 s.|Like variant 1, limited in time.|

Signed out is: menu 'Sign out', locking Windows, the end of the session in variant 3, every new attempt, deleting the key, closing the program.

The status line of the window shows a countdown, two different times of 60 s each: 'Windows Hello asks: please confirm, 57 s left' is the time to answer, 'signed in for a session, 57 s left' is the session of variant 3. It is orange while Windows asks and in the last 10 s of a session, and the program reacts at 0.

Variant 2 creates a key in your Windows account and the file `%LOCALAPPDATA%\Windows-Hello-Demo\key.pub` ( public key, no secret ). An existing key is not replaced; 'delete key' removes both.

**Only `Verified` or a valid signature lets pass.** Cancel, time limit ( 60 s ), any error or missing Hello counts as not confirmed.

**Limit:** the sign-in is valid inside this program only. Whoever may change the files of the program, or replace the public key, can get around it.

```c#
        readonly WindowsHello hello = new WindowsHello( );
        readonly CancellationTokenSource closing = new CancellationTokenSource( );
        readonly HelloSignIn signIn;

		signIn = new HelloSignIn( 
            hello, 
            System.IO.Path.Combine(
                Environment.GetFolderPath( 
                    Environment.SpecialFolder.LocalApplicationData ), 
            		"Windows-Hello-Demo", "key.pub" ) );

```

The source class for the used Windows-Hello. You can see the adding of the key folder here.



```c#
            await Execute( async ( ) => ShowAnswer( "Variant 1",
                await signIn.Confirm( new WindowInteropHelper( this ).Handle, closing.Token ) ) );
```

An example of a call worked as a lambda function. 

```
        private async Task Execute( Func<Task> helloCall )
        {
            menuHello.IsEnabled = false;
            menuSignIn.IsEnabled = false;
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
                menuHello.IsEnabled = true;
                menuSignIn.IsEnabled = true;
                ShowState( );
            }

        }   // end: Execute
```

Here the given call the lambda function is done.

## 2. The menu 'Windows Hello'

The single question without a sign-in: is Hello available, ask for the finger ( 60 s ), ask with a time limit of 10 s, show a protected text only after confirmation.

## 3. Classes and requirements

- 'WindowsHello' 0.1.2: asks Windows Hello, no user interface of its own, one question at a time.
- 'HelloSignIn' 0.1.4: the three variants.
- 'MainWindow' 0.1.9 and 'App' 0.1: the demo. All versions are shown at the start.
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
|countdown in the status line: text, counting, colours, end, and no countdown without a time|test program, state set from outside|14 of 14|
|variants 1 and 3 with the finger, variant 3 cancelled, time limit|by hand|as expected|
|create the key, sign in, refuse a second key, delete|by hand|as expected|
|variant 2 cancelled in the Windows dialog: nobody may be signed in afterwards|by hand|cancelled, not signed in|
|the dialog of variant 2 has no link to the window: does it appear in front?|by hand, one computer|in front of the window|
|locking Windows while signed in ( variant 3 )|by hand|signed out|
|end of the session after the real 60 s ( variant 3 )|by hand, the time itself was not measured|signed out, content hidden|

Not tested: closing the program while Hello asks, a refused finger up to the end, the PIN instead of the finger, a computer without Hello.

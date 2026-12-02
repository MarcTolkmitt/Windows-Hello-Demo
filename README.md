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

## 3. Signatures ( Signieren )

The menu 'Windows SDK', item '3: check signature ...', checks the Authenticode signature of a file you choose. A signature proves two things: the file is unchanged since it was signed ( the hash matches ), and who signed it ( the chain of certificates up to a root that Windows trusts ). A time stamp keeps the signature valid after the certificate has expired.

|The program shows|Meaning|
|-|-|
|valid, embedded in the file|the file carries its own signature|
|valid, found in a catalog of Windows|the file carries no signature itself, a signed catalog of Windows lists its hash ( many files of Windows )|
|NOT valid, the file was changed after signing|one changed byte is enough|
|not signed|no signature and no catalog; also for kinds of files that cannot carry a signature, like text|
|signer, issuer, chain, time stamp|read from the signature|

Afterwards `signtool verify /pa /a` from the Windows SDK checks the same file, so both answers stand side by side. Only checking: nothing is signed, no administrator rights are needed.

```c#
            await Execute( async ( ) =>
            {
                SignatureResult result = await Task.Run( ( ) => SignatureCheck.Check( file ) );
                Display( SignatureCheck.Describe( file, result ) );
                SignToolAnswer tool = await Task.Run( ( ) => SignatureCheck.RunSignTool( file ) );
                Display( "signtool: " + tool.Text );
            } );
```

The call from the menu: first the own check, then signtool. Both run outside the user interface thread.

```c#
                int code = VerifyFile( file, out SignerData signer );
                if ( code != TRUST_E_NOSIGNATURE && code != TRUST_E_SUBJECT_FORM_UNKNOWN && code != TRUST_E_PROVIDER_UNKNOWN )
                    return ( Result( code, false, signer ) );

                // no signature of its own: maybe a catalog of Windows lists the file
                int? catalogCode = VerifyCatalog( file, out SignerData catalogSigner );
                if ( catalogCode != null )
                    return ( Result( catalogCode.Value, true, catalogSigner ) );
```

The embedded signature comes first. Only without one the catalogs of Windows are searched.

```c#
            WINTRUST_DATA data = new WINTRUST_DATA
            {
                cbStruct = ( uint ) Marshal.SizeOf<WINTRUST_DATA>( ),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = choice,
                pInfo = info,
                dwStateAction = WTD_STATEACTION_VERIFY,
                dwProvFlags = WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL
            };
```

WinVerifyTrust is the function of Windows that signtool uses as well. No dialog, no check for revoked certificates, and Windows is told to use only what it has already stored instead of fetching from the internet ( `WTD_CACHE_ONLY_URL_RETRIEVAL`; not measured ).

```c#
            SignatureResult own = Check( tool );
            if ( !own.Valid )
                return ( new SignToolAnswer( false, -1, "not started, its own signature is not valid: " + own.Text ) );
```

signtool is taken only from the folder of the Windows SDK ( `KitsRoot10` in the registry ) and starts only when its own signature is valid. The file goes in as one argument, never as part of a command line.

**Limits:** revoked certificates are not recognised. A changed copy of a file that only a catalog knows shows 'not signed', not 'changed': its hash is in no catalog any more, so changed and never signed look the same. Times are shown in local time; signtool shows the time stamp of a summer date one hour earlier ( it seems to use today's offset ). Without the Windows SDK only the own check runs.

## 4. Debugger ( Debugger )

The menu 'Windows SDK', item '4: debugger, look into a dump of this program', writes a dump of the demo itself, lets two tools look into it and deletes it again. A dump is the frozen state of a program: threads, their stacks and the memory. `cdb` from the Windows SDK is the debugger for the command line; it shows the native stacks. ClrMD ( package `Microsoft.Diagnostics.Runtime` from Microsoft ) reads the same dump in C# and names the C# methods of every thread, which `cdb` alone cannot do.

```c#
                DumpReport report = await Task.Run( ( ) => DumpCheck.Run( TimeSpan.FromMinutes( 5 ) ) );
                foreach ( string line in DumpCheck.Describe( report ) )
                    Display( line );
```

The call from the menu. Dump, `cdb`, ClrMD and deleting all happen in `DumpCheck.Run`, outside the user interface thread.

```c#
            int result = PssCaptureSnapshot( self.Handle, snapshotFlags, contextAll, out IntPtr snapshot );
```

```c#
                if ( MiniDumpWriteDump( snapshot, ( uint ) self.Id, file.SafeFileHandle, heapDump,
                    IntPtr.Zero, IntPtr.Zero, ref callback ) )
                    return ( null );
```

First a snapshot of the process, then the dump is written from the snapshot. Written directly from the running process it failed once ( only part of the memory could be read ) and showed broken stacks.

```c#
            foreach ( string argument in new[ ] { "-sins", "-z", dump,
                "-y", AppContext.BaseDirectory,
                "-i", images,
                "-c", "~*k 40; q" } )
                start.ArgumentList.Add( argument );
```

`cdb` gets fixed commands: the stacks of all threads, then quit. Only installed release software is used, nothing from the internet: the program files come from `System32` and the .NET folder ( `-i` ), the symbols only from the folder of this program ( `-y` ), and the variables for symbol paths are ignored ( `-sins` ). `cdb` starts only when its own signature is valid ( chapter 3 ).

```c#
            using DataTarget target = DataTarget.LoadDump( dump );
            ClrInfo? info = target.ClrVersions.FirstOrDefault( );
```

```c#
            using ClrRuntime runtime = info.CreateRuntime( );
```

ClrMD opens the dump and uses the matching part of the installed .NET runtime to read it.

The program shows the size of the dump and whether it was deleted, the native stack of the thread that wrote the dump, and the C# methods of every thread. Both tools look at the same thread: its number from Windows is kept and searched in both answers.

**Limits:** the dump holds the whole memory of the program; it is written to `%LOCALAPPDATA%\Windows-Hello-Demo\dumps` and deleted at once, but needs about 0.5 GB for a short time. Without the symbol server of Microsoft, `cdb` names functions of Windows only roughly ( export plus offset ) and C# methods not at all. Why no symbol server: a security program blocked one of its downloads ( a storage address of Microsoft that is not part of a release distribution ), so the demo stays with installed software. ClrMD brings 10 more libraries of Microsoft into the program folder ( list below ).

## Classes and requirements

- 'WindowsHello' 0.1.2: asks Windows Hello, no user interface of its own, one question at a time.
- 'HelloSignIn' 0.1.4: the three variants.
- 'SignatureCheck' 0.1.1: checks signatures with WinVerifyTrust, runs signtool for comparison; no user interface of its own.
- 'DumpCheck' 0.1.3: dump of this program from a snapshot, `cdb` and ClrMD look into it, the dump is deleted; no user interface of its own.
- 'MainWindow' 0.2.1 and 'App' 0.1: the demo. All versions are shown at the start.
- .NET 11, `net11.0-windows10.0.26100.0` ( release 11.0.0 ). The Windows part comes from the package `Microsoft.Windows.SDK.NET.Ref`, which the .NET SDK fetches by itself.
- Chapters 3 and 4 need the Windows SDK ( `signtool`, `cdb` ); without it they say so.
- Package `Microsoft.Diagnostics.Runtime` 4.2.751201 ( release, signed by Microsoft and nuget.org ). With .NET 11 it puts these libraries into the program folder ( 3.3 MB together with ClrMD, counted in the built folder ): Azure.Core, Azure.Identity, Microsoft.Bcl.AsyncInterfaces, Microsoft.Diagnostics.NETCore.Client, Microsoft.Identity.Client, Microsoft.Identity.Client.Extensions.Msal, Microsoft.IdentityModel.Abstractions, Microsoft.Security.AntiSSRF, System.ClientModel, System.Memory.Data. Only release versions are used.
- License: Apache 2.0, file `LICENSE`.

## Appendix

### Tests and what they are good for

State 01.12.2026 ( chapters 1 and 2, .NET 10 ) and 02.12.2026 ( chapters 3 and 4, .NET 11 ), one computer ( Windows 11, fingerprint reader ). The tests are small programs kept outside of this repository; the DLL in the test folder was compared with the built one by its hash.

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

|signatures: embedded ( dotnet.exe ), catalog ( notepad.exe, cmd.exe, where.exe, whoami.exe, hosts ), embedded and in a catalog ( kernel32.dll, ntdll.dll ), not signed ( the demo itself ), text file|test program, compared with `Get-AuthenticodeSignature` and `signtool verify /pa` without catalog search|all as expected; for kernel32.dll and ntdll.dll PowerShell names the catalog, signtool confirms the embedded signature|
|an unchanged copy must stay valid, a copy with one changed byte must not|test program|valid / changed after signing|
|the same with notepad.exe, which only a catalog knows|test program|unchanged copy elsewhere: valid ( the catalog looks for the hash, not the path ); changed copy: not signed|
|a catalog file ( `.cat` ) itself|test program|valid|
|empty, missing, locked file, a folder, no path|test program|clear message, no crash|
|signtool: valid, changed, not signed, kernel32.dll, missing file, no path|test program|exit codes 0, 1, 1, 0, 1; without a path not started|
|time stamp compared with `signtool verify /v`|by hand, two files|same time in November, one hour apart in August|
|the menu item exists, version line|UI automation|as expected|
|choosing a file in the real dialog: a catalog file of Windows, a signed program of another company, an unsigned program|by hand, text read from the window|catalog valid, embedded valid, not signed; signtool agreed each time ( exit codes 0, 0, 1 )|
|chapter 3 again after the change to .NET 11|test program|23 of 23, as with .NET 10|
|dump written and deleted, `cdb` and ClrMD find the same thread, ClrMD names the methods up to `Main`|test program, three runs|as expected; dump of the test program 113 MB, 1 to 4 s|
|`cdb` stopped by a time limit of 1 ms: the dump must still be deleted|test program|stopped, deleted|
|nothing fetched from the internet: no symbol cache may appear|test program; a security program watched its log during the runs|no symbol cache, no message|
|no dump left behind ( with a check that a left file would be found )|test program|none left|
|the menu item in the real demo|UI automation, text read from the window|dump 467 MB, deleted, 35 threads, ClrMD shows `App.Main` on the user interface thread, menu enabled again|

Not tested: closing the program while Hello asks, a refused finger up to the end, the PIN instead of the finger, a computer without Hello. Chapter 3: cancelling the file dialog, revoked or expired certificates, a computer without the Windows SDK, whether signtool asks the internet. Chapter 4: a computer without the debugging tools, a dump while Windows Hello asks, very little free disk space, other processor types ( only x64 ).

# Windows-Hello-Demo
A demo program for Windows Hello in C# ( WPF ), made from the template [EmptyWPFwithScroll](https://github.com/MarcTolkmitt/EmptyWPFwithScroll). It asks only with the real dialogs of Windows: no imitated dialog and no countdown in a dialog. Trust comes from authenticity.

## 1. Hello sign-in ( Hello-Anmeldung )

The menu '1: Hello sign-in' offers three variants. Every attempt signs out first, so a failed attempt never leaves an old sign-in behind. While somebody is signed in, the green area with the content is visible and the status line is green.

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
            menuSignatures.IsEnabled = false;
            menuDebug.IsEnabled = false;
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
                menuSignatures.IsEnabled = true;
                menuDebug.IsEnabled = true;
                ShowState( );
            }

        }   // end: Execute
```

Here the given call the lambda function is done.

## 2. The menu '2: Hello question'

**Update 08.12.26:** the menu was called 'Windows Hello' before; every chapter now has a menu of its own with its number.

The single question without a sign-in: is Hello available, ask for the finger ( 60 s ), ask with a time limit of 10 s, show a protected text only after confirmation.

## 3. Signatures ( Signieren )

The menu '3: Signatures (signtool)', item 'Check the signature of a file ...', checks the Authenticode signature of a file you choose. A signature proves two things: the file is unchanged since it was signed ( the hash matches ), and who signed it ( the chain of certificates up to a root that Windows trusts ). A time stamp keeps the signature valid after the certificate has expired.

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
                SignatureResult result = await Task.Run( ( ) => SignatureCheck.Check( file, online ) );
                Display( SignatureCheck.Describe( file, result ) );
                SignToolAnswer tool = await Task.Run( ( ) => SignatureCheck.RunSignTool( file ) );
                Display( "signtool: " + tool.Text );
            } );
```

The call from the menu: first the own check, then signtool. Both run outside the user interface thread. **Update 08.12.26:** `online` is false here and true for 3b, the same function serves both items.

```c#
                int code = VerifyFile( file, out SignerData signer, online );
                if ( code == 0 )
                    return ( Result( code, false, signer ) );
                if ( code != TRUST_E_NOSIGNATURE && code != TRUST_E_SUBJECT_FORM_UNKNOWN && code != TRUST_E_PROVIDER_UNKNOWN )
                {   // embedded, but not valid: a valid catalog is the second answer ( G8, measured 08.12.26 )
                    SignatureResult embedded = Result( code, false, signer );
                    if ( VerifyCatalog( file, out SignerData listed, online ) == 0 )
                        embedded = embedded with { Note = $"a catalog of Windows lists the file and is valid ( signer {listed.Signer} ); signtool /a takes the catalog" };
                    return ( embedded );
                }   // end: embedded, but not valid
```

The embedded signature comes first. Only without one the catalogs of Windows are searched.

**Update 08.12.26:** a file can carry both: its own signature and an entry in a catalog of Windows ( measured with a copy of `hostname.exe`, which only a catalog knows, signed with the test certificate of 3c ). If its own signature is intact but not valid ( 'not trusted' ), that stays the answer of the demo, and the valid catalog is named beside it ( 'Besides: a catalog of Windows lists the file and is valid' ); `signtool verify /pa /a` takes the catalog and says 'valid'. The two answers stand side by side, the demo does not choose for you.

```c#
                // no valid signature of its own: maybe a catalog of Windows lists the file
                int? catalogCode = VerifyCatalog( file, out SignerData catalogSigner, online );
                if ( catalogCode != null )
                {   // the catalog is the result; a broken signature in the file is named beside it ( G7 )
                    SignatureResult listed = Result( catalogCode.Value, true, catalogSigner );
                    return ( broken ? listed with { Note = "the file also carries a signature of its own that does not match its content" } : listed );
                }   // end: the catalog is the result
```

If its own signature does not match ( one byte changed in the signature value, the content unchanged ), WinVerifyTrust treats it as 'no signature' and `signtool verify /pa` even says 'No signature found'. The catalog then decides, and the demo says 'valid, found in a catalog of Windows' and adds 'Besides: the file also carries a signature of its own that does not match its content'.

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

**Update 08.12.26:** signtool itself does go to the internet. The firewall of the security program recorded a connection of `signtool.exe` during a check ( 02.12.2026 ), and Windows stored two answers of an OCSP server ( revocation status of a certificate ) at the time a file with an embedded signature of another publisher was checked. Which of the two, the demo or signtool, fetched them is not known; for the own check of the demo alone it was not measured.

**Update 08.12.26, measured:** the own check of the demo goes to no network. A test program watched the TCP connections of every process ( every 5 ms ) and the cache in which Windows stores what it fetches ( `CryptnetUrlCache` ) while the demo and signtool checked the same files, signed by GlobalSign and by Sectigo, whose revocation status Windows had not stored yet:

|Check|Time|Connections|Fetched|
|-|-|-|-|
|the demo ( `Check` )|7 to 25 ms|none|nothing|
|`signtool verify /pa`, first time|237 to 595 ms|one of signtool, port 80|the OCSP answers of the whole chain|
|`signtool verify /pa`, second time|69 ms|none|nothing ( stored )|

So 'not measured' above is settled for the demo; signtool fetches the revocation status itself.

### 3b. Check a file online, with revocation

The item '3b: check a file online, with revocation ...' checks like the item above and also asks whether a certificate of the chain was revoked. What Windows has not stored yet it fetches from the addresses named in the certificates ( OCSP or a revocation list, port 80 ); the demo itself sends nothing.

**Update 08.12.26, measured:** "the demo itself sends nothing" is too short. Windows fetches inside the process of the demo ( two or three connections of this process were counted ); what goes out is the question for the certificates, nothing of the file.

```c#
            if ( online )
            {   // chapter 3b: revocation of the whole chain, fetched from the internet if Windows has not stored it
                data.fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN;
                data.dwProvFlags = WTD_REVOCATION_CHECK_CHAIN;
            }   // end: chapter 3b
```

|The program shows|Meaning|
|-|-|
|valid ... Besides: the revocation was checked for all 3 certificates below the root: not revoked|signature valid, and Windows reports every certificate below the root as checked and not revoked|
|valid ... Besides: the revocation was NOT confirmed: checked for 1 of 2 certificates below the root ( ... )|Windows says 'valid' although it could not check every certificate; the brackets say which and why|
|NOT checked, the revocation status could not be fetched|offline, or the server does not answer ( not produced yet )|
|NOT checked, the revocation status cannot be checked for this certificate|the certificate names no address ( not produced yet )|

**Update 08.12.26 ( R11, measured with 3d ):** the last two rows do not appear on this computer. Offline and 'no address' come back 'valid' from WinVerifyTrust, and the sentence after 'Besides' says 'NOT confirmed' with the result `0x80092013` ( offline ) or `0x80092012` ( no address ). The reason is a setting of Windows: the Authenticode settings of the user ( `Software Publishing`, `State` = `0x23C00`, the default here ) let an unknown revocation status pass. **Update 08.12.26 ( R11b, review ):** that is an assumption, not measured: the value holds the flags 'offline ok' ( `0x400`, `0x800`, `0x1000`, `0x2000` ) and 'ignore revocation on time stamps' ( `0x20000` ), which would explain it; the check with a changed value was not made. A revoked certificate shows 'NOT valid, revoked' ( `0x800B010C` ).

**Update 08.12.26 ( R10b ):** the sentence after 'Besides' no longer says what was asked for, but what Windows reports for each certificate: every element of the chain carries a revocation info when Windows checked it.

```c#
                if ( revocation == IntPtr.Zero )
                    state = "no revocation info";
                else
                {   // CERT_REVOCATION_INFO.dwRevocationResult
                    int result = Marshal.ReadInt32( revocation, 4 );
                    if ( result == 0 )
                        checkedCount++;
                    state = result == 0 ? "checked, not revoked" : $"result 0x{result:X8}";
                }   // end: CERT_REVOCATION_INFO.dwRevocationResult
```

Measured with three chains: without the online check Windows reports 0 of 3 certificates checked, with it 3 of 3 ( also when the answers were already stored, then without a connection ). A program signed in 2015 whose certificate expired in 2016 but carries a time stamp is 'valid' for WinVerifyTrust, although for its own certificate Windows reports `0x80092013` ( revocation status could not be fetched ) and only the certificate above it was checked; the demo shows 'NOT confirmed: checked for 1 of 2'. Why Windows lets that pass is not known ( assumed: the time stamp ). Before this change the demo said 'checked: not revoked' here.

**Update 08.12.26 ( R11 ):** 'four chains', not three: the Adobe chain was measured as well. The assumption 'the time stamp' is probably wrong: with 3d a certificate without a time stamp whose revocation could not be fetched was 'valid' as well; the setting named above ( `State` `0x23C00` ) would explain both ( assumed, see above ). Not proved for the program of 2015 itself. The sentence counts only the first simple chain of Windows ( `rgpChain[0]` ); further chains, which Windows builds only over a trust list, are not counted. The fields of the chain are read with structures laid out like the Windows headers; their places were checked for 64 bit only. When the signer is a trusted root itself, the sentence says so: Windows does not check the revocation of a root.

The online check also covers the chain of the time stamp: for the program of Acer Windows fetched the revocation list of the time stamp authority of GlobalSign ( `gstimestampingg2.crl` ). The note counts only the chain of the signer.
|not trusted, not signed, changed|as above, nothing beside it|

Measured 08.12.26 with a program signed by Acer ( GlobalSign ): the first check took 1.1 s, two connections of the demo, four answers fetched ( two revocation lists, two OCSP answers ); the second check 4 ms without a connection.

**Limits:** a revoked certificate was not at hand, so 'revoked' was never shown. The sentence 'was checked: not revoked' is added by the demo whenever the online check says 'valid'; that Windows really asked was shown only by watching the network ( a test version without the revocation flags still printed the sentence and was caught only there ). 'Offline' was not tested. **Update 08.12.26 ( R10b ):** the sentence now follows what Windows reports per certificate ( above ); the test version without the revocation flags now fails at the sentence itself. 'Revoked' and 'offline' are still not produced. **Update 08.12.26 ( R11 ):** 3d produces both ( below ).

```c#
            SignatureResult own = Check( tool );
            if ( !own.Valid )
                return ( new SignToolAnswer( false, -1, "not started, its own signature is not valid: " + own.Text ) );
```

signtool is taken only from the folder of the Windows SDK ( `KitsRoot10` in the registry ) and starts only when its own signature is valid. The file goes in as one argument, never as part of a command line.

**Limits:** revoked certificates are not recognised ( **Update 08.12.26:** by the item above; 3b asks for them ). An expired certificate is not shown as 'expired' while Windows does not trust it: a copy signed with a certificate that expired a minute later shows 'not trusted' before and after ( measured 08.12.26 ); signtool does not sign at all with a certificate that has already expired ( 'No certificates were found that met all the given criteria' ). A changed copy of a file that only a catalog knows shows 'not signed', not 'changed': its hash is in no catalog any more, so changed and never signed look the same. Times are shown in local time; signtool shows the time stamp of a summer date one hour earlier ( it seems to use today's offset ). Without the Windows SDK only the own check runs.

```c#
                bool broken = code == TRUST_E_NOSIGNATURE && ( HasSigner( file ) || HasEmbeddedSignature( file ) );
```

```c#
                if ( broken )
                    return ( new SignatureResult( SignatureState.Tampered, "NOT valid, the file carries a signature that does not match its content",
                        false, null, null, 0, null, code ) );
```

**Update 08.12.26:** for a file whose signature does not match its content, for example a catalog with one changed byte in its signature, WinVerifyTrust answers 'no signature' ( `0x800B0100` ), the same as for a file that was never signed. The demo looks into the file itself: if it is a signed message with a signer, it says 'NOT valid' instead of 'not signed'. Only files that begin like a signed message are read for this, a program file is not.

**Update 08.12.26, later:** the same holds for a program file: with one byte changed in the value of its embedded signature WinVerifyTrust answers 'no signature' as well. For program files the demo now reads the headers ( `HasEmbeddedSignature`: an entry in the certificate table ) and says 'NOT valid, the file carries a signature that does not match its content' instead of 'not signed'; if a catalog of Windows lists the file, the catalog is the answer and the broken signature is named beside it ( above ).

**Limit, measured 08.12.26:** Windows chooses the kind of check by the name of the file. An unchanged, signed catalog renamed to `.exe` shows 'changed after signing' ( `0x80096010` ), although nothing was changed; the same bytes as `.cat` or `.p7s` show the right answer. So a file with a wrong ending can be called changed.

### 3c. Sign a copy with a test certificate

The item '3c: sign a copy of this program with a test certificate' makes a certificate of its own and signs a copy of the program with it. Windows does not trust such a certificate, so the copy must show 'not trusted'; a copy of the copy with one changed byte must show 'changed after signing'.

```c#
            using RSA key = RSA.Create( 3072 );
            CertificateRequest request = new CertificateRequest( Subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1 );
            request.CertificateExtensions.Add( new X509BasicConstraintsExtension( false, false, 0, true ) );
            request.CertificateExtensions.Add( new X509KeyUsageExtension( X509KeyUsageFlags.DigitalSignature, true ) );
            request.CertificateExtensions.Add( new X509EnhancedKeyUsageExtension( new OidCollection { new Oid( codeSigning ) }, false ) );
```

The certificate is only for signing code, it is not a certification authority, and it is valid for one year. It lives in the store of the current user ( `CurrentUser\My` ); its private key cannot be exported and never exists as a file.

```c#
            List<string> arguments = new List<string> { "sign", "/fd", "SHA256", "/sha1", thumbprint, "/s", "My" };
            if ( timestampServer != null )
                arguments.AddRange( new[ ] { "/tr", timestampServer, "/td", "SHA256" } );
            arguments.Add( file );
```

signtool signs with fixed arguments: SHA256, the certificate chosen by its thumbprint, no time stamp ( a time stamp only in 3e ). The signed copy goes to `%LOCALAPPDATA%\Windows-Hello-Demo\signed`; the program itself stays unchanged. Started as `dotnet Windows-Hello-Demo.dll` the demo still signs its own program file, not `dotnet.exe`.

The item 'Delete the test certificate, the signed copies and the catalog' removes the certificate together with its key, the signed copies and the catalog of 3f.

**Limits:** the signature is trusted on no computer, also not on this one; trust from others needs a public certificate, which costs money every year. Whether `signtool sign` goes to the internet was not measured ( the certificate names no address to fetch from, and no time stamp is asked for ).

**Update 08.12.26, measured:** `signtool sign` without a time stamp opens no connection and fetches nothing ( watched as in chapter 3; 170 to 280 ms ). With a time stamp ( 3e ) it opens exactly one, to the time stamp server.

### 3e. Sign a copy with a time stamp

The item '3e: sign a copy with a time stamp ( timestamp.digicert.com )' signs a copy like 3c and asks a time stamp server for a signed time ( RFC 3161 ). The time stamp proves that the signature existed at that time; that is why a signature stays valid after its certificate has expired, if the certificate was valid when the time stamp was made. The copy is called `-stamped`.

```c#
        public const string TimestampServer = "http://timestamp.digicert.com";
```

The server is fixed in the program ( DigiCert, the address as DigiCert documents it ); only signtool talks to it. It receives the hash of the signature, not the file, and sees the address of the computer. The check afterwards shows the time stamp ( 'Time stamp: 08.12.2026 07:43:12' ), the copy stays 'not trusted' ( test certificate ).

|Measured 08.12.26|Time|Connections of signtool|
|-|-|-|
|3e with `timestamp.digicert.com`|460 to 880 ms|one, `216.168.244.9:80`|
|3e with an address where nothing answers ( `http://127.0.0.1:9`, test only )|2.1 s|one, refused; 'SignTool Error: The specified timestamp server either could not be reached ...', reported as 'not signed', no copy checked|
|3c, no time stamp|90 to 170 ms|none|

**Limits:** the time stamp of a certificate that expired afterwards was not checked here, because Windows does not trust the test certificate and shows 'not trusted', not 'expired' ( chapter 3, Limits ). **Update 08.12.26 ( R11 ):** checked with 3d: expired without a time stamp 'NOT valid, expired' ( `0x800B0101` ), with a time stamp of DigiCert 'valid'. Without the internet 3e fails with the message above. The server could be slow or gone; signtool waits on its own, the demo stops it after 60 s.

### 3d. Trust a test CA for a moment ( logged )

The item '3d: trust a test CA for a moment ( logged ): revoked, offline, expired' produces the answers that a certificate which Windows does not trust can never show. It makes a certification authority ( CA ) of its own, lets Windows trust it for the time of the item, signs six copies of the program with certificates of this CA and checks them; then the CA is taken out again.

First the demo asks for the finger ( 60 s ); without it nothing is trusted. Then Windows itself asks in its own dialog whether the CA may be added to the trusted roots of the current user ( `CurrentUser\Root` ); the dialog names the thumbprint, which the demo shows beforehand. Removing asks again. No administrator rights are needed. 'No' in that dialog makes `Add` throw ( 'The operation was cancelled by the user' ); then nothing is trusted.

```c#
                root.Open( OpenFlags.ReadWrite );
                root.Add( caPublic );
```

|Copy|Certificate|The program shows|
|-|-|-|
|offline|revocation address where nothing answers|valid ... NOT confirmed ( result `0x80092013` )|
|no-address|no revocation address|valid ... NOT confirmed ( result `0x80092012` )|
|good|revocation list of the demo|valid ... checked for all 1 certificates below the root: not revoked|
|revoked|the same list, its serial number in it|NOT valid, revoked ( `0x800B010C` )|
|expired|valid for 90 s, checked after it expired|NOT valid, expired ( `0x800B0101` )|
|expired-stamped|the same with a time stamp of DigiCert|valid|

The revocation list comes from the demo itself: a small listener on `127.0.0.1` with a free port, only for this item, signed by the CA. The key of the CA exists only in memory and is gone after the item; the CA is valid for one hour. The certificates of the copies stay in `CurrentUser\My` only during the item. Offline and no-address are checked first, because Windows uses a revocation list of the same issuer that it already has, also for a certificate whose own address does not answer ( measured: 'offline' showed 'not revoked' after 'good' ).

Every change of the trusted roots is written to `%LOCALAPPDATA%\Windows-Hello-Demo\trust-log.txt` ( only appended ): added, removed, the check that no test CA is left, with time, thumbprint, subject and end of validity. A CA left behind by a run that ended early is named at the start and removed by the delete item of 3c. **Update 08.12.26 ( R11b ):** 3d itself removes it as well at its start, before it makes a new CA; Windows asks, and the log says 'left over, removed'.

Before the trust and after the removal the copies show 'NOT valid, the chain is incomplete' ( `0x800B010A` ): the CA exists nowhere else, so Windows cannot even build the chain.

**Limits:** while the item runs, Windows trusts the CA for every program of this user, for up to about two minutes. If the program is killed in that time, the CA stays trusted until the next start or the delete item ( valid for one hour only ). 'Expired' needs about 90 s of waiting. Measured on one computer, without administrator rights; a computer with other Authenticode settings may show 'offline' as 'NOT valid'.

**Update 08.12.26 ( R11b, review ):** closing the window while 3d runs used to end the program at once, so the CA stayed trusted, like after a kill. Now the window stays open, the waiting stops, Windows asks to remove the trust, and only then the program ends:

```c#
            if ( trustRun != null && !trustRun.IsCompleted )
            {   // chapter 3d runs: stop its waiting, close only after the trust was removed ( Windows asks )
                e.Cancel = true;
                closeAfterTrust = true;
                closing.Cancel( );
```

**Update 08.12.26 ( R12 ):** 'No' in that removal dialog keeps the CA trusted: the program still ends, the log says 'NOT removed', and the CA stays in `CurrentUser\Root` ( without its key, valid for less than an hour ) until the next start of 3d or the delete item of 3c removes it.

The revocation list of the demo used to stop for good when one connection broke; then every later check would have said 'offline'. Now a broken connection is counted and the service goes on.

### 3f. Catalog

The item '3f: catalog for this program, signed with the test certificate' builds a catalog over the program file and its DLL. A catalog ( `.cat` ) is a signed list of hashes; the files in it carry no signature themselves. Windows signs most of its own files this way.

```c#
                SignToolAnswer make = SignatureCheck.RunTool( new[ ] { "-v", definition }, 30, "Succeeded", "makecat.exe", CatalogFolder );
```

`makecat` from the Windows SDK builds the catalog from a definition ( `.cdf`, SHA256 ). It reads only ASCII and drops every other letter, so the files go in as copies with plain names and the definition contains no paths. The catalog is then signed with the test certificate of 3c and every file is checked against exactly this catalog:

|File|The program shows|
|-|-|
|the program and its DLL|not trusted ( listed, signed by the test certificate )|
|a copy of the program with one changed byte|not listed in this catalog|
|the definition ( `.cdf` )|not listed in this catalog|

The catalog is not installed in Windows ( that needs administrator rights ), it stays in `%LOCALAPPDATA%\Windows-Hello-Demo\catalog`. The program shows whether the test certificate was made now or was already there, with its thumbprint.

**Limits:** `makecat` writes a catalog even when it fails, so an old catalog is deleted first. If copying a file fails, the copies made until then are removed again; a copy that is in use stays and is named, and the delete item of 3c removes it later. Measured without administrator rights.

## 4. Debugger ( Debugger )

The menu '4: Debugger (cdb, ClrMD)', item 'Look into a dump of this program', writes a dump of the demo itself, lets two tools look into it and deletes it again. A dump is the frozen state of a program: threads, their stacks and the memory. `cdb` from the Windows SDK is the debugger for the command line; it shows the native stacks. ClrMD ( package `Microsoft.Diagnostics.Runtime` from Microsoft ) reads the same dump in C# and names the C# methods of every thread, which `cdb` alone cannot do.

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
                if ( MiniDumpWriteDump( snapshot, ( uint ) self.Id, file.SafeFileHandle, fullDump,
                    IntPtr.Zero, IntPtr.Zero, ref callback ) )
                    return ( null );
```

First a snapshot of the process, then the dump is written from the snapshot. Written directly from the running process it failed once ( only part of the memory could be read ) and showed broken stacks.

```c#
            if ( symbolServer )
                start.ArgumentList.Add( "-n" );   // noisy from the start, measured 08.12.26: "!sym noisy" comes after the first loads
            foreach ( string argument in new[ ] { "-sins", "-z", dump,
                "-y", symbols,
                "-i", images,
                "-c", symbolServer ? "!sym noisy; ~*k 40; q" : "~*k 40; q" } )
                start.ArgumentList.Add( argument );
```

`cdb` gets fixed commands: the stacks of all threads, then quit. Only installed release software is used, nothing from the internet: the program files come from `System32` and the .NET folder ( `-i` ), the symbols only from the folder of this program ( `-y` ), and the variables for symbol paths are ignored ( `-sins` ). `cdb` starts only when its own signature is valid ( chapter 3 ).

**Update 08.12.26 ( R12b ):** the paragraph above holds for the first item. The code shows the arguments since 'DumpCheck' 0.2.1: with the second item, 'Look into a dump with the Microsoft symbol server', `-y` gets `srv*<cache>*https://msdl.microsoft.com/download/symbols` behind the folder of this program, and `!sym noisy` makes `cdb` name the addresses it asks.

**Update 08.12.26 ( R12c ):** since 'DumpCheck' 0.2.2 the second item also starts `cdb` with `-n`. `!sym noisy` comes only after `cdb` has opened the dump, and while opening it `cdb` already loads symbol files: in a measurement these loads did not appear in the output at all, with `-n` they did. Every request to the symbol server ends with a line `SYMSRV:  RESULT: 0x…`; the report counts them: `0x00000000` found ( in the cache or loaded ), `0x80190194` not on the server ( HTTP 404, e.g. a program that is not from Microsoft ), every other code failed. `cdb` goes on without a file that failed, so the report names these codes.

```c#
            ( string name, string path )? choice = CdbChoice( CdbCandidates( ) );
```

`cdb` now comes from the WinDbg package of Microsoft when this user has it ( found with `PackageManager.FindPackagesForUser`, then `<install folder>\amd64\cdb.exe`, not the short link in `WindowsApps` ), otherwise from the Windows SDK. The WinDbg one is newer ( 10.0.29708 against 10.0.26100 here ) and names the C# methods of a thread even without any symbol file ( measured: `SymbolTest!SymbolTest.Program.Main` where the SDK one shows only `System_Private_CoreLib+0x…` ). Both start only with a valid signature; the report names which one ran and its version.

```c#
            using DataTarget target = DataTarget.LoadDump( dump );
            ClrInfo? info = target.ClrVersions.FirstOrDefault( );
```

```c#
            using ClrRuntime runtime = info.CreateRuntime( );
```

ClrMD opens the dump and uses the matching part of the installed .NET runtime to read it.

The program shows the size of the dump and whether it was deleted, the native stack of the thread that wrote the dump, and the C# methods of every thread. Both tools look at the same thread: its number from Windows is kept and searched in both answers.

**Update 08.12.26:** `cdb` shows only the native part of that stack and ends before the first C# method; for the same call it showed 1 to 4 lines ( six runs ). Why the number changes was not checked. The C# part of the same thread comes from ClrMD.

A dump that an earlier run left behind ( the program ended during the look ) is removed at the start of the next run, and the report says so.

**Limits:** the dump holds the whole memory of the program; it is written to `%LOCALAPPDATA%\Windows-Hello-Demo\dumps` and deleted at once, but needs about 0.5 GB for a short time. Without the symbol server of Microsoft, `cdb` names functions of Windows only roughly ( the nearest exported name plus an offset, which is often a different function ) and C# methods not at all. Why no symbol server: during a test the security program Avira blocked one storage address on Azure, to which the symbol server had redirected, as malware ( from its own log ); the symbol server itself was not blocked. Since then the demo stays with installed software. Two demos started at the same time can remove each other's dump in a short moment between writing and looking. ClrMD brings 10 more libraries of Microsoft into the program folder ( list below ).

**Update 08.12.26 ( R12b ):** the symbol server is now an item of its own; the first item stays as before, without the internet. The second item keeps what it fetched in `%LOCALAPPDATA%\Windows-Hello-Demo\symbols`, and shows how long `cdb` ran, the files and MB in that cache before and after, and the hosts `cdb` named. The third item, 'Delete the symbol cache', removes that folder and says how much it held. The symbol files ( PDB ) are not signed: they are trusted only through the TLS connection and the GUID and age that the signed program file names; the report says so. Measured on this computer with an empty cache: `cdb` ran 86 to 138 s ( four runs, two of them by an earlier test program ) and fetched 8 files of 76 to 157 MB, depending on the modules in the dump; the next two looks of the last test took about 1 s from the cache, without a connection. In the run before, the second look still fetched 2 more files ( 157 MB in all ); why the first one had not fetched them was not found. During these runs the security program showed no new message in its log.

**Update 08.12.26 ( R12c ):** 'hosts named by `cdb`' is only `msdl.microsoft.com`, but the connections went to five addresses: the server redirects the downloads to storage of Microsoft on Azure, which `cdb` does not name; the report now says so. The symbol cache lies in the folder of this user, so every program of this user can write into it; a symbol file placed there would be read by `cdb` like a downloaded one ( it changes only what the report shows, the program files come from the installed folders ). If the cache cannot be counted ( a folder without access, a folder that vanishes while it is counted ), the report says so and counts 0; before, the look ended with an error and without its report. When `cdb` did not run ( not found, signature not valid ), the report says that and no longer 'cdb ran 0.0 s'. The unfinished first look above: in R12c a test run once showed a request that failed with `0x80072EE2` ( time-out of WinHTTP ), and the next look fetched more; runs without a failed request fetched nothing more. That the earlier run had the same cause is an assumption ( it was not counted then ).
**Update 09.12.26 ( R12d ):** two corrections to the sentences above: 'runs without a failed request' was **one** counted run; and the copy 'with the old counting' in the tests below was a copy that does not catch the denied access, which is the old behaviour, not the old code. Since 'DumpCheck' 0.3.0: when `cdb` reaches the time limit with the symbol server, the report counts the requests up to the stop and says 'stopped at the time limit' ( before it showed '0 found' although files had been loaded ); if the output of the stopped `cdb` cannot be read, it says 'not counted'. 'Delete the symbol cache' on a cache it cannot count says 'deleted files not counted' and why ( before: '0 files left' while the folder stayed ). The report says 'symbol requests' instead of 'symbol files': it counts the answers of the server, and whether `cdb` asks twice for one file was not tested.

**Update 09.12.26 ( R12e ):** since 'DumpCheck' 0.3.1 a failed reading of the output of `cdb` no longer throws: after a stop the report said 'cdb did not run' although `cdb` had run; now it says that the output could not be read. A failed error output alone no longer stops the counting. 'cdb ran … s' now counts only from the start of `cdb` to its end or stop; before it also held the check of its signature ( measured 14 to 62 ms ) and the wait for the output after a stop ( up to 5 s ).

**Update 09.12.26 ( R12f, chapters 3 and 4 compared ):** chapters 3 and 4 both start a tool of Microsoft with a time limit and read its output ( `signtool` and `makecat` in chapter 3, `cdb` in chapter 4 ), and both delete a folder of their own and count what they deleted. Since 'SignatureCheck' 0.4.0 chapter 3 reads the output of a tool that has ended the same way as chapter 4: before, a failed reading threw and the display said 'could not run' although the tool had run and had an exit code; now it says 'output could not be read'. Since 'DumpCheck' 0.3.2 chapter 4 waits up to 5 s after a stop until `cdb` is gone and else names its process id, as chapter 3 did already ( stopping a process that has just ended does not throw, measured with .NET 11 ). When `cdb` ended by itself and only its output could not be read, the report no longer says that it was stopped. Different on purpose: chapter 3 gives the time in milliseconds ( its tools run for a fraction of a second ), chapter 4 in seconds ( `cdb` may run for minutes ); chapter 3 deletes only the files in its folder and counts them, because it makes no subfolders, chapter 4 deletes the symbol cache with its subfolders and counts files and bytes.

## 5. Performance ( wpr, wpaexporter )

The menu '5: Performance (wpr, wpaexporter)', item 'Record the demo's own events', records for about a second only the events of this demo with the Windows Performance Recorder ( `wpr` ) and reads them back with `wpaexporter`, both from the Windows Performance Toolkit of the Windows SDK. The demo writes its events through its own `EventSource`; nothing of other programs is kept.

```c#
    [EventSource( Name = PerfShared.ProviderName )]
    public sealed class DemoEvents : EventSource
```

`wpr` can record only with administrator rights ( measured: without them `-start` is refused ). The demo itself stays without rights. It asks for the finger first, then Windows asks ( UAC ) for a small program of its own, `WprHelper.exe`, which lies next to the demo and has no window.

```c#
                PerfReport report = await PerfCheck.Run( async ( ) => ( await hello.Available( ) ).Text, closing.Token );
```

The call from the menu. The work that is measured is small and real: the question whether Windows Hello is available. Around it the demo sends three events.

```c#
                using NamedPipeServerStream pipe = NamedPipeServerStreamAcl.Create( PerfShared.PipeName( id ), PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, PipeRules( ) );
```

```c#
                    if ( !GetNamedPipeClientProcessId( pipe.SafePipeHandle, out uint client ) || client != ( uint ) process.Id )
```

The demo and `WprHelper` talk through a pipe that only this user and the Administrators may open. The only thing `WprHelper` gets from outside is the name of this pipe. The demo checks that the other end of the pipe is really the process it started.

`WprHelper` with administrator rights:

- starts `wpr` and `wpaexporter` only when their signatures are valid ( chapter 3 );
- touches no recording of `wpr` that runs already ( another program, an earlier run ): it does not record then and says why;
- writes profile, recording and table into a new folder under `Windows\Temp` that only Administrators and SYSTEM may use, and checks that folder after making it. The demo runs without rights and must not be able to change what is given to `wpr`;
- records only the provider of the demo ( no kernel events ), waits up to 10 s for 'stop' from the demo, stops, lets `wpaexporter` write the table and sends back only the lines of the demo;
- cancels the recording if it still runs and deletes the folder, also after an error.

Time limits: `wpr` 30 s per call, `wpaexporter` 60 s, the demo waits 120 s for `WprHelper` ( the question of Windows is open during that time ).

```c#
                string? exportProfile = PerfShared.ExporterProfile( File.ReadAllText( catalog ), out string problem );
```

`wpaexporter` needs a profile that says which table to write. The demo takes `Catalog\TelemetryEvents.wpaProfile` of the toolkit and removes three things from a copy: the filter on the telemetry keyword ( with it the own events did not appear at all, measured ), the grouping and the sums ( with them the events were counted instead of listed ). If the number of places to change is not exactly 2, 2 and 42, as in the installed version 11.7.395, nothing is changed and the report says so: a different toolkit could mean something else.

Measured on this computer ( four test runs with administrator rights ): `wpr` starts in about 100 ms and stops in 0.5 to 0.7 s; the recording is 384 to 640 KB; `wpaexporter` takes about 4 s; all in about 5 s. The table also holds 6 lines of Windows itself ( 9 in all ), which the demo leaves out.

**Not chosen: the group 'Performance Log Users'.** Windows has a group whose members may record events without administrator rights ( `S-1-5-32-559`, empty on this computer ). Putting this user into it would spare the question of Windows. The demo does not do it and does not advise it:

- every program of this user could then record events of other programs without any question;
- it is a lasting change for the whole computer, not for one run;
- whether `wpr` then really works without administrator rights was not measured.

**Limits:** `WprHelper` is not signed, so Windows names an 'unknown publisher' when it asks. Security programs may look closely at an unsigned program with administrator rights that starts `wpr`; in the tests below Avira logged nothing about it. Chapter 5 needs the Windows Performance Toolkit ( Windows SDK ); without it the report says so.

**Update 09.12.26 ( R14 ): one single file, checked before Windows asks.** Windows checks only the signature of `WprHelper.exe` when it asks. In a normal .NET build that file only starts .NET; the code is in `WprHelper.dll`, and two text files ( `.deps.json`, `.runtimeconfig.json` ) say what to load. All of them lay in a folder that every program of this user may change: a program could have swapped the dll and still Windows would have named the signer of the exe. Therefore `WprHelper` is now published as one single file ( it uses the installed .NET, 130 KB ), and before Windows asks the demo checks:

```c#
                string? refused = CheckHelper( helper, notes );
```

- a `WprHelper.dll`, `.deps.json` or `.runtimeconfig.json` next to it: not started ( left over from an older build, or put there );
- signed and valid: started, the report names the signer;
- not signed ( as built from this repository ): started, the report says so;
- signed but not valid ( changed, broken, not trusted, expired ): not started, Windows is not asked.

Still open: between this check and the start the file could be swapped. Closing that would need a copy into a folder that only Administrators may change, which needs the rights first. The first build loads the runtime packages for `win-x64` from nuget.org once ( 4.7 minutes measured here, then 0.1 s ).

Signed on this computer with a key of its own ( not part of this repository ): the first time Windows offered only 'No' ( the reason was not found: the chain was valid, Smart App Control off, Code Integrity logged nothing about it ), the second time 'Yes' worked.

**Update 09.12.26: the reason for 'only No' was found, it was not the signature.** On this computer Windows asks for a sign-in instead of Yes or No ( 'Prompt for credentials on the secure desktop', `ConsentPromptBehaviorAdmin` = 1, set on purpose ). Then the question of Windows is the finger itself: while it waits for the finger it shows only 'No'. The logs of the biometric service and the security log show it: every run that recorded had two fingers ( one for the demo, one for Windows ) and a sign-in of `consent.exe`; the run with 'only No' had one finger and no sign-in. Unsigned runs needed the second finger the same way. On a computer with the usual setting Windows asks 'Yes' or 'No'.

## 6. App Certification Kit ( appcert )

The Windows App Certification Kit of the Windows SDK installs a program from its installer, starts it, uninstalls it and writes a report: 23 tests for a desktop program, each PASS, WARNING or FAIL. The menu '6: App Certification Kit (appcert)' reads such a report and explains it, or compares two of them. The demo starts nothing and writes nothing; the kit is run beforehand, by hand.

```
appcert.exe test -apptype desktop -setuppath "<installer>.msi" -setupcommandline "/qn /norestart" -waittimeout 900 -appusage permachine -reportoutputpath "<report>.xml"
```

`appcert.exe` lies in `C:\Program Files (x86)\Windows Kits\10\App Certification Kit` and asks for administrator rights. The folder `CertReports` next to the demo holds three reports of this computer ( kit 10.0.26100.7705 ), `package.xml` of a package ( below ); the other two were taken with an installer made for this test from the WPF template EmptyWPFwithScroll of the author: `before.xml` as the template comes, `after.xml` with three changes. Paths that named the user were replaced by `C:\Users\user\Downloads\` ( so the place shown for test 7 and the installer in test 2 is not the real one ), the parts about the computer ( installed programs, certificates, Secure Boot, the id of the run ) were taken out; the results are those of the original reports ( checked by the tests below ).

```c#
                    if ( !int.TryParse( ( string? ) test.Attribute( "INDEX" ), out int index ) || index <= 0 )
```

The tests are recognised by their number ( `INDEX` ), not by their name: the kit writes names, descriptions and messages in the language of Windows, here German. The explanations of the demo are in English and belong to the number; what a test checks follows the description of the kit, 'measured here' only what the two runs showed; a number the demo does not know shows the description of the kit.

```c#
            XmlReaderSettings settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
```

A report is a file from somewhere. The demo refuses a DTD ( so no entities and nothing loaded from elsewhere ), reads at most 50 MB and says clearly when a file is empty, no XML or no report of the kit. A test without a number, a number twice or a test without a result is named, not guessed.

```c#
            foreach ( int index in old.Keys.Union( now.Keys ).OrderBy( i => i ) )
```

'Compare two certification reports' shows only the tests whose result changed, by number; a test in only one of the reports shows as 'missing' on the other side. Two reports of different kinds ( an installer and a package, below ) are said to be so, and the tests of only one kind are listed by number in one line each.

What the two reports show ( measured here, 09.12.2026 ):

|Test|before|after|What helped|
|-|-|-|-|
|12 remove all files and folders|WARNING|PASS|`ARPNOMODIFY`: the kit uninstalls with the command shown in 'Installed apps', as it stands ( read in its log ). WiX writes `MsiExec.exe /I{…}` there ( change ); the kit started it, and the program stayed. With `ARPNOMODIFY` it is `/X{…}`|
|7 install into 'Program Files'|WARNING|PASS|`ARPINSTALLLOCATION`: without it the kit took the folder the installer was started from|
|2 signed files|WARNING|PASS|exe, dll and installer signed ( with a certificate only this computer trusts )|
|3 writing into %WINDIR%|WARNING|WARNING|four files `~DF….TMP` in `C:\Windows\SystemTemp`, most likely from Windows Installer itself ( assumption )|
|64 compatibility manifest|WARNING|WARNING|not changed: the template is the author's|
|65 high DPI|WARNING|WARNING|the same|

**Update 09.12.26 ( 64 and 65 ):** the template now has an own `app.manifest` ( EmptyWPFwithScroll 1.2.1 ), and so has this demo since package 0.6.9 ( file `app.manifest` ). It names Windows 10 and 11, `PerMonitorV2` and the execution level `asInvoker`. Measured with the kit, each time a signed installer made the same way as above:

|Run|Result|What changed|
|-|-|-|
|template 1.2.0, manifest without execution level|WARNING, 21 PASS, 2 WARNING|64 and 65 PASS, but **11 'execution level' WARNING**: without an own manifest the .NET SDK embeds one with `asInvoker`; an own manifest replaces it ( read in the two builds )|
|template 1.2.1|WARNING, 22 PASS, 1 WARNING|against 'after' only 64 and 65, both PASS|
|this demo 0.6.8 ( without ) and 0.6.9 ( with the manifest )|WARNING, 20 PASS, 3 WARNING and WARNING, 22 PASS, 1 WARNING|only 64 and 65, both PASS|

```xml
<requestedExecutionLevel level="asInvoker" uiAccess="false" />
```

The warning left in all of them is test 3. Whoever adds an own manifest to a .NET program has to name the execution level again; nothing warns about it but this test of the kit.

The two lines in the WiX file of the installer ( the whole setup stays outside of this repository ):

```xml
<Property Id="ARPNOMODIFY" Value="1" />
<SetProperty Id="ARPINSTALLLOCATION" Value="[INSTALLFOLDER]" After="CostFinalize" />
```

Pitfalls found with the kit:

- it needs a shortcut in the Start menu; without one it stops the whole run ( 'No shortcut detected' ) and writes no report;
- it finds the installed program through the program inventory of Windows. A program removed earlier with the same name and version stays there with its old product code, also after `appcert reset`, and the kit then waits for that old product. Every test installer needs its own product name;
- it uninstalls with `/X` but without `/qn`, so Windows Installer asks 'Do you really want to uninstall this product?'; somebody has to click 'Yes';
- during the run it turns off the Program Compatibility Assistant service ( `PcaSvc` ) and the Fault Tolerant Heap. After a complete run both were back; after a run that stopped they stayed off and had to be set back by hand;
- `appcert reset` sets nothing back and deletes the logs of the kit; copy them first.

**Not chosen: the demo does not start the kit itself.** The kit needs administrator rights, installs and uninstalls a program for minutes ( measured here: 1 min 50 s and 5 min 34 s ), turns off services and does not turn them on again after a stop, keeps removed programs in mind through the inventory and waits for a click during the uninstall. That is a step to do on purpose, not an item in a menu. Reading the report needs no rights.

**Limits:** only reports of kit 10.0.26100.7705 in German were read; the English explanations belong to the numbers measured here. An English report was not available; the tests make one by replacing the names.

**Update 09.12.26: where the names come from.** The kit takes names and descriptions of the tests from a language file of its own, `configuration_locdata.xml` in the folder of the language ( `de-de`, `en-us` and 12 more ), one entry `T<number>` per test. All 23 names and descriptions of the two German reports are exactly those of `de-de` under the number of the test ( checked by the tests below ). So an English Windows would show the names of `en-us`, and the tests now build the English report from them; its messages stay German, they come from the test libraries of the kit.

**A packaged app ( MSIX ), measured 09.12.26.** The same template, signed, as an MSIX package: an `AppxManifest.xml` with a desktop app ( `runFullTrust` ), plain logos of its own, packed with `makeappx` and signed with the certificate that only this computer trusts.

```
appcert.exe test -appxpackagepath "<package>.msix" -reportoutputpath "<report>.xml"
```

The kit does not install the package. Its log shows that it unpacks it into `C:\WINDOWS\temp\appcert_<n>`, checks the files there and deletes the folder; a run took 45 s. Afterwards the lists of programs, packages, services, scheduled tasks, firewall rules, folders, registry keys and certificates were the same as before, and `PcaSvc` and the Fault Tolerant Heap were not touched. The report names the kind of app ( `APP_TYPE="Centennial"`, a desktop program in a package; an installer gives `"Desktop"` ) and has 24 tests, only 2 and 11 of them also in the report of the installer. 11 tests carry `OPTIONAL="TRUE"`, and the kit does not count them for the overall result:

```c#
            List<string> results = tests.Where( t => !t.Optional ).Select( t => t.Result ).Distinct( ).ToList( );
```

|Test|package|with PerMonitorV2|What was found|
|-|-|-|-|
|92 DPI awareness|WARNING|PASS|the manifest of the exe names no `PerMonitorV2`; written into it with `mt.exe` and signed again, only this test changed|
|88 blocked executables ( optional )|FAIL|FAIL|the exe refers to `shell32.dll!ShellExecuteW`, the dll does not; the exe is the start program ( apphost ) of .NET, and every `apphost.exe` of the installed .NET packs contains the reference|
|46 debug configuration|PASS|PASS|the log of the kit shows that it could not read the .NET 10 library ( `System.Runtime 10.0` not resolved ); the PASS does not include it|
|overall|WARNING|**PASS**|PASS although 88 still failed: optional tests do not count|

`CertReports/package.xml` is the first of these reports: the publisher replaced by `CN=Example Publisher` and the publisher id the package name carries by `xxxxxxxxxxxxx`, the parts about the computer taken out as above.

Pitfalls found with packages:

- a FAIL does not mean a failed report: the demo marks the optional tests and counts like the kit; 'CertReport' 0.1.1 counted them and said 'Note: the tests give FAIL, the report says WARNING' ( and '… says PASS' for the second report );
- a PASS is not always a full check: test 46 passed without reading the .NET 10 library;
- change the manifest of the exe before signing: after `mt.exe` on an exe that was already signed, `signtool` failed twice ( exit code 1 ); with the unsigned build both worked.

**Limits ( MSIX ):** one package, one version of the kit, x64; no bundle, no ARM64, no store submission. The text of the log about test 88 says 'passed' while the test frame ends it as 'Fail' ( both in the log of the kit ); the report follows the frame.

**The kit uses the Application Verifier ( chapter 7 ).** After the runs of this chapter `%USERPROFILE%\AppVerifierLogs` held 9 logs of the programs the kit had started ( `msiexec.exe` 7 times, the template, `dotnet.exe` ), none of them with a stop. The kit switched the verifier off again, but left the keys of these programs under `Image File Execution Options` without any value ( no effect ).

## 7. Application Verifier ( appverif )

The Application Verifier of the Windows SDK watches a program while it runs: handles, heaps, locks, memory and more ( 'layers' ). When the program does something wrong, it stops it ( a 'verifier stop' with a number, for example `0x300` ) and writes a log. It is switched on per program name in the registry, under `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options`: for every program of that name, for every user, until it is switched off. So the demo does not switch it on: the menu '7: Application Verifier (appverif)' only shows for which programs it is on, which logs there are, and explains a log.

```
appverif.exe -enable Handles Heaps -for VerifierProbe.exe
cdb.exe -c "sxd ch;g;!avrf;k 12;q" VerifierProbe.exe doppelt
appverif.exe -logtoxml "%USERPROFILE%\AppVerifierLogs\VerifierProbe.exe.2.dat" "<log>.xml"
appverif.exe -delete settings -for VerifierProbe.exe
```

`appverif.exe` lies in `C:\Windows\System32` ( version 10.0.26100.7705 here ) and asks for the highest rights the user has; it was run with administrator rights. `VerifierProbe` is a small program kept outside of this repository, like the tests: it closes the same handle twice through P/Invoke ( `CloseHandle` ), on purpose, or once.

|Run ( measured here, 09.12.2026 )|Result|
|-|-|
|the probe closes the handle twice, without the verifier|exit code 0; the second `CloseHandle` only returns false|
|the same with the layers Handles and Heaps, under `cdb` with `sxd ch`|verifier stop `0x300`, 'Invalid handle exception for current stack trace', layer Handles; the log has this entry with the stack|
|the same without a debugger|exit code `0xC0000421`, the same entry in the log|
|the probe closes the handle once, with the verifier|exit code 0, a log without an entry|
|the demo ( built from the commit of chapter 6 ) with Exceptions, Handles, Heaps, Locks, Memory and TLS, driven through chapter 6 by the test with UI automation|all 35 checks passed, the log has no stop|
|the 9 logs the kit of chapter 6 left|each one session, no stop|

Only the registry entries of the program name changed while the verifier was on ( compared with the whole key before and after ); Avira logged nothing about the runs. `VerifierLogs` next to the demo holds two of these logs as XML, unchanged: `handle-closed-twice.xml` ( the probe without a debugger ) and `demo-no-stop.xml` ( the demo ). They name no user and no computer, only times, a process id and addresses.

```c#
                if ( dlls.Length == 0 && ( flagValue < 0 || ( flagValue & VerifierFlag ) == 0 ) )
```

'Show the settings and logs' reads `Image File Execution Options` ( every user may read it ) and the folder `AppVerifierLogs`. A program counts as switched on when its key names `VerifierDlls` or its `GlobalFlag` has the bit `0x100`; the layers are the subkeys appverif writes ( `Handles-{…}` ). A key without a `GlobalFlag` must not count: in a first version of this line a missing value read as -1, which has every bit set, and 66 of the 93 keys on this computer would have shown as switched on ( a test copy with that mistake fails, appendix ).

```c#
            if ( root == null || root.Name != avrf + "logfile" )
```

'Explain a verifier log' reads a log that appverif turned into XML ( `-logtoxml` ); the binary logs ( `.dat` ) are not read. The root must be `logfile` in the namespace `Application Verifier`; as in chapter 6 a DTD is refused, at most 50 MB are read. Every stop is shown with its layer, number, the text of the verifier, the parameters and the first 12 lines of the stack; the demo explains only `0x300`, the stop it measured, and says so for any other number. A session without a stop is said to be one, with the measurement behind it: the probe gave an entry with its mistake and none without it.

Pitfalls found:

- `appverif -export log -for <program>` gives only the newest log of a program; `-logtoxml <log> <xml>` turns each one ( found in the help text inside `appverif.exe` );
- under `cdb` without `sxd ch` the debugger stops at the first exception ( `c0000008` from `vfbasics` ), before the verifier does: `!avrf` then says 'No verifier stop active' and the log stays empty;
- switching off ( `-delete settings` ) leaves the key of the program without values. On this computer 27 keys had no value: the 5 left here, 5 named like the installers the kit ran in chapter 6 ( so the kit probably switched the verifier on for the installers too, assumed from the names ), and 19 of another program. A key without value does not prove the verifier, so the demo only lists them. The two keys of this chapter were deleted afterwards; deleting one in the 64-bit view also removed it under `WOW6432Node`, the 32-bit view showed the same keys;
- without a debugger a stop ends the program ( exit code `0xC0000421` ), so a program under the verifier can end where it did not before;
- `cdb` took the symbol server of Microsoft ( chapter 4 ); a run took about 3 minutes.

**Limits:** one computer, appverif 10.0.26100.7705, x64; only the stop `0x300` was produced; the demo does not switch anything and does not read the binary logs; a `GlobalFlag` stored as a number was not seen here ( appverif wrote text, `0x100` ), it is read as a number all the same.

## 8. Packages ( makeappx )

An app package ( MSIX, earlier APPX ) is a ZIP file with three parts of its own: `AppxManifest.xml` says who the app is and which rights it asks for, `AppxBlockMap.xml` holds a SHA-256 hash for every block of up to 64 KB of every file, and `AppxSignature.p7x` is the signature, which covers the block map. `makeappx.exe` of the Windows SDK packs a folder into such a file; `signtool` signs it ( chapter 3 ). The menu '8: Packages (makeappx)' opens a package and says in words what it is, then computes every block again: so it shows whether the content is still the one that was packed. It installs nothing and needs no rights.

```
makeappx.exe pack /d <folder> /p Sample.msix /o
makeappx.exe unpack /p Sample.msix /d <folder> /o
signtool.exe sign /fd SHA256 /sha1 <thumbprint> /s My <package>
```

`SamplePackages` next to the demo holds two packages made this way from a folder with a manifest, the three logos and a text file `read me.txt`: `Sample.msix` ( 4,420 bytes ) as `makeappx` 10.0.26100 wrote it, and `Sample-broken.msix`, the same file with one byte of the logo `StoreLogo.png` changed directly in the file. They are not signed and have no program: `makeappx` refuses a manifest whose `Executable` is not in the folder, so the sample has no `Applications` at all. The publisher `CN=Windows-Hello-Demo Sample` belongs to no certificate.

|Package ( measured here, 09.12.2026 )|What the menu says|
|-|-|
|`Sample.msix`|who and version, no program, the rights `internetClient` and `runFullTrust` in words, not signed, all 5 blocks match|
|`Sample-broken.msix`|`StoreLogo.png` could not be read: the checksum of the ZIP ( CRC32 ) does not match; 1 problem|
|the demo 0.6.9 packed with its manifest and signed with the test certificate of this computer|the signer, how long its certificate is valid and its thumbprint; 27 files, all 505 blocks match|
|the same, one byte of the library changed and the package written again by a program|block 1 of the library does not match; the ZIP itself is fine, because the program wrote a new CRC32|

`makeappx unpack` refuses the broken sample with the error `0x80070017` ( on this German Windows 'Datenfehler (CRC-Prüfung)', a data error found by the CRC ); the package written again by .NET it refuses for another reason ( '0x80511007 … A file descriptor is missing' ), so only the demo finds the changed block there.

```c#
                    if ( block < hashes.Length && Convert.ToBase64String( SHA256.HashData( buffer.AsSpan( 0, length ) ) ) != hashes[ block ] )
```

Each file of the block map is read in blocks of 64 KB, and the hash of every block is compared with the one written when it was packed. The file is read one byte further than the block map says, so a longer file is noticed; a shorter one gives fewer bytes than the size there. When the ZIP itself reports a damage ( .NET checks the CRC32 at the end of each file ), the blocks checked until then are kept and named in the same line; for a small file .NET gives out nothing, so only the CRC32 is named.

```c#
                    string name = Uri.UnescapeDataString( entry.FullName ).Replace( '/', '\\' );
```

Names in the ZIP are written like an address ( `read%20me.txt` ), in the block map as they are ( `read me.txt` ), with a backslash. Without this line every file with a space or a folder would count as missing.

```c#
                List<string> notListed = entries.Keys.Where( k => !listed.Contains( k ) && !ownFiles.Contains( k, StringComparer.OrdinalIgnoreCase ) )
```

A file in the package that the block map does not name is a problem too: nothing protects it. Only the parts of the package itself are left out: the block map, `[Content_Types].xml`, and what signing adds ( `AppxSignature.p7x`, `AppxMetadata\CodeIntegrity.cat` ); the manifest is in the block map.

The signature is only read: who signed and with which certificate. Whether it fits the content and whether Windows trusts the signer is not checked here; Windows checks both when it installs, and `signtool verify /pa <package>` checks it before. A bundle of packages ( `.msixbundle` ) is named and refused, with the advice to unpack it with `makeappx unbundle`. As in chapters 6 and 7 a DTD is refused.

**Resources in more than one size ( makepri ).** A package can carry a picture in several sizes: the name says the scale, `StoreLogo.scale-100.png` and `StoreLogo.scale-200.png`, and the manifest names only `StoreLogo.png`. `makepri.exe` writes the table Windows chooses from ( `resources.pri` ):

```
makepri.exe createconfig /cf priconfig.xml /dq en-US /o
makepri.exe new /pr <folder> /cf priconfig.xml /mn <folder>\AppxManifest.xml /of <out>\resources.pri /o
makepri.exe dump /if <out>\resources.pri /of dump.xml /dt detailed /o
```

Measured here with the sample folder and the logo in two sizes: `new` wrote two files, `resources.pri` ( 1,144 bytes ) with the logo for scale 100 and the manifest, and `resources.scale-200.pri` ( 1,016 bytes ) with the logo for scale 200. The reason is in the configuration `createconfig` wrote: `autoResourcePackage` for language, scale and DirectX level, so the sizes go into resource packages of their own. `dump` shows `StoreLogo.png` with the candidate `Assets\StoreLogo.scale-100.png` in the first file and `Assets\StoreLogo.scale-200.png` in the second. The demo does not use resources; this part is explained only, not in the menu.

Pitfalls found:

- `.gitignore` files made for NuGet leave out every folder named `packages`, so the samples lie in `SamplePackages`;
- `makeappx pack` checks the manifest: the program named in `Executable` must be in the folder;
- a program that changes one file inside a ZIP must close the stream it read before it deletes the entry; otherwise the delete fails and a second entry of the same name is added, and the package seems unchanged;
- PowerShell 5.1 ( .NET Framework ) read the broken logo without noticing the CRC32, .NET 11 refuses it.

**Limits:** one computer, `makeappx` and `makepri` 10.0.26100, x64; nothing was installed; only one test certificate signed; bundles are not opened; the hash methods other than SHA-256 are named but not checked.

## 9. Manifest ( mt )

Every program for Windows can carry a manifest: a small XML text inside the file ( a resource of type 24 ) that Windows reads before the program starts. It says with which rights the program wants to run ( `asInvoker`, `highestAvailable`, `requireAdministrator` ), for which Windows versions it was made, how it scales on a screen with more dots per inch ( DPI ), and which system libraries it needs in which version. `mt.exe` of the Windows SDK writes the manifest out of a file and into it. The menu '9: Manifest (mt)' reads it without any tool, for this program or for any `.exe` or `.dll`, says in words what it means, and shows the XML. The file is only read as data ( `LoadLibraryEx` with `LOAD_LIBRARY_AS_DATAFILE` and `LOAD_LIBRARY_AS_IMAGE_RESOURCE` ): nothing of it runs, and no rights are needed.

```
mt.exe -nologo -inputresource:Windows-Hello-Demo.exe;#1 -out:demo.manifest
mt.exe -nologo -manifest my.manifest -outputresource:copy.exe;#1
```

The number after `#` says what the manifest is for: 1 for a program, 2 for a DLL, 3 for a DLL the loader of the system does not use. The demo reads all of them.

|File ( measured here, 10.12.2026, Windows 11 x64 )|What the menu says|
|-|-|
|the demo itself|`asInvoker`, Windows 10 and 11, DPI `PerMonitorV2` ( and `true/pm` for older Windows ); the bytes are exactly those of `app.manifest`|
|`WprHelper.exe` of chapter 5|the manifest the .NET SDK puts into every program without one of its own: name `MyApplication.app`, `asInvoker`, no Windows version, no DPI|
|`notepad.exe`|`asInvoker`, `PerMonitorV2`, `longPathAware`, Common-Controls 6|
|`regedit.exe`|`highestAvailable`: an administrator gets the UAC question, other users start it normally|
|`mmc.exe`|two manifests, `#1` and `#3`; `dpiAware` false: Windows stretches it|
|`changepk.exe`|`requireAdministrator`, and a note: the prefix `asmv3` is used without being declared|
|`kernel32.dll`|no manifest|
|`adal.dll`|a manifest `#2` for a DLL|

`changepk.exe` is a finding: its manifest writes `<asmv3:application>` without declaring `asmv3`. Strict XML readers refuse that, `mt` too ( exit 31, 'Windows konnte die angeforderten XML-Daten nicht analysieren', on this German Windows ), and the first version of the demo did the same. Windows itself accepts it ( see below ). So the demo reads such a manifest a second time with the missing prefixes given and says so in a line `note:`.

```c#
                catch ( XmlException ) when ( prefixes.Count > 0 )
```

The second reading starts whenever the strict one fails and the text uses prefixes it does not declare; it does not look at the message of the error, which may come in the language of the computer.

**Does Windows accept it?** Whether Windows itself takes a manifest is asked with `CreateActCtx`, the function the loader uses for it: it builds the activation context from that resource of the file, without starting anything and without rights. The demo shows its answer as the first line of every manifest.

```c#
            IntPtr handle = CreateActCtxW( ref context );
            if ( handle == new IntPtr( -1 ) )
```

`CreateActCtx` gives back an invalid handle when Windows refuses the manifest; the reason comes from Windows, in its language. The answer holds for this computer: Windows also resolves what the manifest asks for ( Common-Controls 6, other side-by-side assemblies ), so a 'no' can also mean that something is missing here, not that the manifest is wrong. The demo is meant for 64-bit programs like itself; 32-bit files are not looked at. Measured here: every manifest in the table above is accepted, the one of `changepk.exe` too. A copy of the demo with a broken manifest is refused, and so is a copy whose execution level is the unknown word `asInvokeX` ( '… da die Side-by-Side-Konfiguration ungültig ist', on this German Windows ): an unknown level is no harmless typo, Windows does not start such a program.

`mt` does not give out the bytes as they are stored: it writes the XML anew ( UTF-8 with a byte order mark and its own XML declaration, empty elements written out, the comment before the root element left out, the one inside kept; the manifest of the demo has 1,898 bytes in the file and 1,136 from `mt` ). The test therefore compares the content, not the bytes: names, attributes and text of every element must be the same. The demo reads the text as UTF-8 or UTF-16 by its byte order mark, without one by its first character as the XML standard says ( appendix F ); another encoding named in the XML declaration is not taken into account.

A DTD is refused, as in chapters 6 to 8: a manifest could otherwise hide its execution level in an entity. A value the demo does not know ( a Windows version by an unknown GUID, an unknown level, an unknown DPI value ) is named as unknown, not counted as good; settings it does not explain ( `gdiScaling`, `longPathAware` … ) are only listed.

**Other tools of this kind ( rc, mc, midl, cppwinrt ).** They translate sources for C and C++ programs and are explained only: `rc.exe` compiles a resource script ( `.rc`: icons, version, dialogs, and the manifest as resource 24 ) into a `.res` file the linker puts into the program; `mc.exe` compiles the messages of an event log ( `.mc` ) into a resource and a header; `midl.exe` compiles interface descriptions ( `.idl` ) for COM and Windows Runtime; `cppwinrt.exe` writes the C++ headers for Windows Runtime from `.winmd` files. A .NET program needs none of them: the .NET SDK embeds the manifest itself ( `<ApplicationManifest>` in the project file ).

Pitfalls found:

- a .NET program without a manifest of its own still has one ( `MyApplication.app` ), so 'no manifest' and 'the default manifest' are two different answers;
- `mt` refuses some manifests of Windows itself ( `changepk.exe` ), so its exit code says nothing about whether Windows accepts the manifest; `CreateActCtx` does;
- an unknown execution level is no harmless typo: Windows refuses the whole manifest;
- the message for a file that is no program comes in the language of Windows ( '%1 ist keine zulässige Win32-Anwendung' ).

**Limits:** one computer, `mt` 10.0.26100, x64; manifests were only written into copies made by the test ( never into the demo or a file of Windows ); of how Windows treats a manifest only one thing is checked, whether it accepts it ( `CreateActCtx` ); which settings it really takes is not.

## 10. UI automation ( inspect, accevent )

A screen reader does not see pixels. It asks Windows for the elements of a window through UI automation: their type ( button, menu item, text ), name, automation id, access key and whether they can take the keyboard focus. Test programs work the same way; the click tests of this demo find every menu by its automation id. `inspect.exe` of the Windows SDK shows this tree for any window, `accevent.exe` shows the events, for example where the keyboard focus goes. The menu '10: UI automation (inspect, accevent)' does the same for its own window, in words, and starts `inspect`.

- **Show the element tree of this window:** one line per element of the control view ( the view `inspect` shows first ), indented by its depth, then the findings: an element that can be used but has no name ( a screen reader can only say 'Button' ), an automation id used twice ( a test program finds only the first ), a menu item without an access key.
- **Record the focus in this window for 10 s:** every change of the focus in this program, with the time; the menus stay usable, so that the focus can be moved through them with the mouse or the keyboard. Events of other programs are only counted, not named.
- **Start inspect:** `inspect.exe` from the newest Windows SDK.

```c#
                List<UiNode> nodes = await Task.Run( ( ) => UiTree.Read( System.Windows.Automation.AutomationElement.FromHandle( handle ) ) );
```

UI automation asks the window for every value it gives out. A program that reads its own window must therefore do it from another thread: on the thread of the window it would wait for itself. The demo reads in `Task.Run` and records the focus the same way.

What the demo finds in its own window ( measured here, 10.12.2026 ): 42 elements and 6 findings: the six small buttons of the two scroll bars have no name; they come from the template of WPF, not from this program. The menu bar had no name either ( 7 findings in package 0.7.3 ); since 0.7.4 it is called 'Chapters' ( `AutomationProperties.Name` in the XAML ). All ten chapter menus have an access key ( `Alt+1` … `Alt+9`, and `Alt+0` for chapter 10 ). The tree is not fixed: once the text is longer than the window, the scroll bar gets two more buttons ( page up, page down ), and the demo itself made it so by writing the tree out. **Update 10.12.26 ( R23, package 0.7.6 ):** with the menu of chapter 11 the tree has 44 elements, the findings are the same 6.

`inspect` asks in its manifest for `uiAccess` ( chapter 9 ): it may read and control the windows of other programs. Such a program is only started by the shell of Windows, so the demo starts it with `UseShellExecute`; started directly ( `CreateProcess` ) Windows refuses it with error 740, 'the requested operation requires elevation' ( measured ). The test asked `inspect` to close with a window message; it was still running 10 s later, and the test ended its process.

Pitfalls found:

- inside its own process UI automation delivers every focus event twice to every handler; another process gets it once. Measured with a small probe ( 10.12.2026, three buttons, 6 changes of the focus ):

|Case|in the own process|in another process|
|-|-|-|
|one handler inside, one outside|12 ( each twice )|6|
|one handler inside, none outside|12 ( each twice )|–|
|two handlers inside|24: each handler twice, in turns|6|

  Both deliveries are the same in every value ( element, thread, object id and child id 0, 0 to 2 ms apart ), whether UI automation or WPF itself moved the focus; it is not the bridge of the old MSAA events ( that was the first guess, and it is wrong ). Why UI automation delivers twice inside the process was not examined. Since package 0.7.4 the demo shows one line per change: an event for the element that already has the focus is counted, not shown, and the result line names both numbers ( '3 focus changes in this program ( 6 events: in its own process each arrives twice )' ). When the focus goes to another program in between and comes back to the same element, that is a change again. **Update 10.12.26 ( R22b, package 0.7.5 ):** a second probe showed that the rule of 0.7.4 was too narrow, and so was the first sentence of this point. In the process of the demo the focus events of *another* program arrive twice as well; a handler in another process got everything once, also when that process had a window of its own. What causes the second delivery is still not known. When the focus comes back from another window to a *different* element, WPF first names the element that had the focus before, then the new one, and the second delivery repeats both ( C, A, C, A ): 0.7.4 showed four lines where there were two. And when the active window changes, one more event arrives about 10 ms later through the bridge of the old MSAA events ( object id −4 ); so the bridge does take part, but not in the doubling. Since 0.7.5 an element that arrived less than 50 ms before is counted, not shown ( measured: 0 to 2 ms for the second delivery, about 10 ms for the bridge ), and the result line says '( 6 events: each arrived twice )';
- WPF names the access key of a top menu `Alt+F`, of an item in a submenu only `F`; Windows itself names the key of the system menu 'ALT + Speicherplatz' on this German Windows ( 'Speicherplatz' is storage space, the space bar is meant );
- the items of a submenu are only in the tree while it is open, and then twice ( under the menu item and in the window of the open submenu ); the findings about access keys cover the top menus, and the items of a submenu only when it is open;
- registering for the focus events took more than a second here; focus changes made meanwhile arrived together at the start of the recording ( 0.0 s ). The time of a line is when the event arrived;
- reading a window changes it when the result is written into the same window.

**Limits:** one computer, `inspect` and `accevent` 7.2 of the Windows SDK 10.0.26100, x64; only the window of the demo is read, never another program; the findings are three simple rules, not a full check of accessibility ( contrast, order of the Tab key, names that make sense are not looked at ); `accevent` itself is not started, the demo records only the focus, no other event.

## 11. Events ( EventSource, tracelog )

Windows has one system for the events of all programs: Event Tracing for Windows ( ETW ). A program writes events through a provider, a session collects them into a file or hands them on. Chapter 5 records them with `wpr`, which needs administrator rights. .NET has a second way that needs none: inside its own process a program may read the events of its own `EventSource` and of the .NET runtime with an `EventListener`. The menu '11: Events (EventSource, tracelog)' ( `Alt+E` ) shows both sides.

- **Show the events of this program for 10 s:** an `EventListener` in the demo switches on the own source `WindowsHelloDemo` ( the same as in chapter 5 ) and the runtime with two keywords, garbage collection and exceptions. To have something to show, the demo writes an event, throws an exception and catches it at once, forces a garbage collection and writes a second event; the menus stay usable meanwhile. The own events, every thrown exception and every start of a garbage collection get a line; everything else is only counted, by name. The last lines name all event sources of the process and the numbers.
- **Explain tracelog and list the sessions:** `tracelog.exe` of the Windows SDK ( checked by its signature ) lists the ETW sessions with `-l`, which only reads; the demo names them, says whether it runs with administrator rights or in the group 'Performance Log Users', and shows the commands that would record the events of the demo into a file, with the GUID of its provider.

```c#
                    EnableEvents( source, EventLevel.Informational, ( EventKeywords ) RuntimeKeywords );   // 0x1 garbage collection, 0x8000 exceptions
```

What it shows here ( measured 10.12.2026 ): in 10 s about 30 events, 2 of the demo, the rest of the runtime; the exception of the demo with type and text, the garbage collection with reason 1 ( forced ). The process has eight event sources, seven of them from .NET itself. Without administrator rights `tracelog -l` lists 1 session ( with them 38 ); the start of a session is refused with error 5 ( access denied ). The user here is not in the group 'Performance Log Users', which would allow it.

Pitfalls found:

- the runtime hands its events over in another thread, later than the own events written after them ( measured with the test in four recordings: the exception arrived 8 to 22 ms after the first own event, the second own event 2 to 5 ms after it ); the time of a line is when it arrived, so an exception can stand after an own event written later. After the time is up the demo waits 1.5 s more ( `Drain` ) so that the last events of the runtime are not lost; a recording of 0 s still showed them ( test ).
- for every exception the runtime writes `ExceptionThrown_V1` and then `ExceptionThrownStop`; counting every name that begins with `ExceptionThrown` counts each exception twice ( the first version of the class did so; the test found it ). Since then only `ExceptionThrown` and its versions `_V…` count, the same for `GCStart`.
- an `EventListener` gets `OnEventSourceCreated` for the sources that already exist from the constructor of its base class, before the body of its own constructor runs: fields with an initializer are set then ( C# runs them first ), a field set in the constructor is still empty. The class gives the clock in the constructor, so `OnEventWritten` must allow it to be missing ( then the time is 0 ).
- the listener sees only its own process; the events of other programs need an ETW session, and that needs rights.
- **Update 11.12.26 ( R23b, package 0.8.0 ):** a recording that is stopped early saw its own stop: waiting with `Task.Delay( time, stop )` threw a `TaskCanceledException`, and the runtime reported it as one more exception of the recording ( one line more, "2 exceptions" where the program threw one; found in the review of the run ). Since 0.2.0 the class waits without an exception ( `ConfigureAwaitOptions.SuppressThrowing` ); the test checks that no such line appears. The delays above came from five recordings, not four. `tracelog -l` is now also judged by its exit code ( 0 here without rights, measured ): any other code is shown with the first line of its message instead of a list of sessions.

**Limits:** one computer, `tracelog` of the Windows SDK 10.0.26100, x64; the demo never starts an ETW session ( a session with administrator rights was not part of this chapter ); only two keywords of the runtime are switched on; at most 300 lines are shown, each value cut after 80 characters.

## 12. DirectX ( fxc, dxc )

The Windows SDK has two compilers for shaders, the small programs that run on the graphics card: `fxc` translates HLSL into DXBC ( shader model 5, Direct3D 11 ), `dxc` into DXIL ( shader model 6, Direct3D 12 ). The menu '12: DirectX (fxc, dxc)' ( `Alt+D` ) takes one compute shader, y = 1.1 · x + 0.3, through both and runs it. Direct3D 11 is called without any package: the demo calls its COM interfaces through function pointers, by their place in the table of each interface ( from `d3d11.h` and `dxgi.h` of the Windows SDK ).

- **Show the tools and the devices:** `fxc`, `dxc` and the two libraries of `dxc` with version and signature; the graphics card and WARP ( the software device of Windows ) with name, memory, feature level and whether shaders may use `double`.
- **Compile the shader with fxc and dxc:** the shader into DXBC and into DXIL, a second time with `precise`, and once with a missing semicolon, which both must refuse. For each result the size and the parts of its container; the files lie in `%LOCALAPPDATA%\Windows-Hello-Demo\Shaders`.
- **Run it on the graphics card and on WARP, compare with the CPU:** the DXBC of `fxc`, with and without `precise`, over 1,000,003 values on both devices; each result is compared bit by bit with the CPU, once rounded twice ( multiply, round, add, round ) and once rounded once ( fused multiply and add, `MathF.FusedMultiplyAdd` ). At the end the DXIL of `dxc` is given to Direct3D 11, which must refuse it.

```c#
                fixed ( byte* p = shader )
                    hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, void*, nuint, IntPtr, IntPtr*, int> ) Function( device, 18 ) )( device, p, ( nuint ) shader.Length, IntPtr.Zero, &cs );   // ID3D11Device::CreateComputeShader
```

What it shows here ( measured 11.12.2026, Intel(R) Graphics, 128 MB of its own memory ): feature level 12_1 on both devices; the graphics card cannot use `double` in shaders, WARP can. `fxc` writes 860 bytes ( parts RDEF, ISGN, OSGN, SHEX, STAT ), `dxc` 3,412 bytes ( SFI0, ISG1, OSG1, PSV0, STAT, HASH, DXIL ). The same DXBC computes differently on the two devices: the graphics card matches the fused way in all 1,000,003 values, WARP the way with two roundings; the two ways differ in 299,673 values, by one step of the last bit. With `precise` both devices round twice.

Pitfalls found:

- for `1.1f * x + 0.3f` `fxc` writes one instruction, `mad`, and leaves it to the driver whether it rounds once or twice; so one compiled shader gives different bits on different devices. `precise` makes `fxc` write `mul` and `add` apart ( 880 instead of 860 bytes ), then both agree. Results of a shader that must be equal everywhere need `precise` ( or must allow the last bit to differ ).
- Direct3D 11 refuses DXIL ( `CreateComputeShader` ends with `E_INVALIDARG` ); a shader for it must come from `fxc`. `dxc` with the profile `cs_5_0` does not refuse, it raises the profile to 6.0 with a warning ( measured with the probe before this chapter ).
- `dxc` ends with an HRESULT when it fails ( 0x80004005 ), `fxc` with 1; the demo shows a negative exit code in hex.
- the place of `D3D11_FEATURE_DOUBLES` is 1 ( 0 is the threading question ); asked with 0, the answer was an error, and the first probe took it for "no".

**Limits:** one computer, one graphics card ( Intel ); `fxc` 10.0.26100.7705 and `dxc` 1.8.2502.11 of the Windows SDK 10.0.26100, x64; only compute shaders, only `float`; Direct3D 12 and running DXIL are not part of this chapter ( **Update 11.12.26:** they are now, next section ); the times shown include the start of the device and say little.

### 12b. Direct3D 12

The fourth item, **Run it on Direct3D 12: DXBC and DXIL, with and without precise**, runs the same shader through Direct3D 12, again without any package ( function pointers by their place in the tables of `d3d12.h`, `dxgi.h`, `dxgi1_4.h` ). It compiles five forms: `fxc` with the profile `cs_5_1` without and with `precise` ( DXBC ), `dxc` with `cs_6_0` without `precise`, with `precise` and with `-Gis` ( strict IEEE; DXIL ). For each it shows the size, whether the root signature is in the shader, and the lines of the listing that compute. Then each form runs on every graphics card and on WARP over 1,000,003 values and is compared bit by bit with the CPU, as in item 3; per device a last line says what `precise` did in DXBC and in DXIL. The very last line says for each DXIL form whether `dxc` wrote `fmul` and `fadd` with the flag `fast`, read from its listing ( "not seen" when there is none; **Update 11.12.26:** before 0.8.3 this line was written in advance; **Update 14.12.26:** since 0.9.0 it names the flag `contract` as well, because in the LLVM of DXIL `contract` alone also allows multiply and add to be fused; a form without either flag reads "without "fast" or "contract"" ).

```c#
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, uint, uint, void> ) Function( list, ListSetComputeRoot32BitConstant ) )( list, 0, ( uint ) x.Length, 0 );   // ID3D12GraphicsCommandList, place 33: N for the shader
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, ulong, void> ) Function( list, ListSetComputeRootShaderResourceView ) )( list, 1, Address( bx ) );          // place 39: X
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, ulong, void> ) Function( list, ListSetComputeRootUnorderedAccessView ) )( list, 2, Address( by ) );         // place 41: Y
```

What it shows here ( measured 11.12.2026, Intel(R) Graphics, driver 32.0.101.7079 ): WARP rounds twice in all five forms. The graphics card fuses in four of them; it rounds twice only for the DXBC with `precise`. In DXIL it fuses even with `precise` and with `-Gis`, although `dxc` writes `fmul` and `fadd` without the flag `fast` there ( without `precise` it writes `fmul fast`, `fadd fast` ). So on this driver `precise` keeps the bits equal across devices only in DXBC.

Pitfalls found:

- the places in the tables must not be counted by the lines with function pointers: methods that return a struct stand twice in the C part of `d3d12.h` ( an `#if` and its `#else` ), and every place after the first of them comes out too high ( `CreateCommittedResource` 29 instead of 27 ). Each method has exactly one mark `DECLSPEC_XFGVIRT( interface, method )`; the places here were counted by it and checked against Direct3D 11, whose places were measured before ( 3, 18, 33 ). The test reads that count and compares every place of the demo with it.
- a root descriptor ( a buffer given straight in the root signature ) carries no length, so `GetDimensions` does not work through it; the number of values comes as a root constant. The root signature stands as an attribute in the HLSL, and the device takes it from the compiled shader ( part `RTS0` ); the shader of item 3 has no such part and is refused by `CreateRootSignature`.
- the sizes of the structures are checked against the C headers before anything runs ( 20, 56, 16, 56, 32, 16 bytes on x64 ); with one wrong size nothing is called.
- the driver may keep a cache of compiled shaders; each DXIL form was also run alone in its own process and in the other order, with the same result ( probe before this section ).

**Limits:** one graphics card ( Intel ) and WARP; only the profiles `cs_5_1` and `cs_6_0`, not `-Gfp` or higher shader models; without the debug layer of Direct3D 12; the reason why the driver fuses the DXIL with `precise` was not found ( a guess: DXIL marks only `fast`, not "do not contract", for each instruction; not checked in the specification ).

## Classes and requirements

- 'WindowsHello' 0.1.2: asks Windows Hello, no user interface of its own, one question at a time.
- 'HelloSignIn' 0.1.4: the three variants.
- 'SignatureCheck' 0.4.0: checks signatures with WinVerifyTrust, from stored data only or online with revocation ( 3b, says per certificate what Windows reports ), also against one given catalog, names a second answer for the same file ( catalog and own signature ), runs the tools of the Windows SDK with a time limit and reads their output after the end or a stop without throwing ( `OutputAfterStop`, used by chapters 3, 4 and 5 ); no user interface of its own.
- 'TestSigning' 0.2.0: the test certificate of chapter 3c, signs a copy of the program, with a time stamp in 3e; no user interface of its own.
- 'TestAuthority' 0.1.2: the test CA of chapter 3d, trusted for a moment and logged, its revocation list, the six copies; closed while Windows still asks to trust the CA, it checks nothing after 'Yes' and removes the trust at once; no user interface of its own.
- 'TestCatalog' 0.3.1: the catalog of chapter 3f; no user interface of its own.
- 'DumpCheck' 0.3.2: dump of this program from a snapshot, `cdb` ( WinDbg first, else the Windows SDK ) and ClrMD look into it, with the symbol server of Microsoft only on request, the dump is deleted, an old dump of an earlier run as well; deletes the symbol cache; no user interface of its own.
- 'PerfShared' 0.1: what the demo and `WprHelper` share in chapter 5: the `EventSource` of the demo, the profiles for `wpr` and `wpaexporter`, reading the table, the lines of the pipe.
- 'PerfCheck' 0.1.1: chapter 5 on the side of the demo, without rights: checks `WprHelper` ( one file, signature ), pipe, start of `WprHelper` through UAC, the events around the work, the report; no user interface of its own.
- 'WprHelper' 0.1 ( own program `WprHelper.exe`, folder `WprHelper`, published as one single file next to the demo when it is built, project file 0.1.1 ): chapter 5 with administrator rights, no window.
- 'CertReport' 0.1.2: chapter 6, reads a report of the App Certification Kit ( installer or package ), explains it by the numbers of the tests, counts like the kit without the optional tests and compares two reports; only reading, no rights; no user interface of its own.
- 'VerifierReport' 0.1: chapter 7, shows for which programs the Application Verifier is switched on, the keys without value and the logs, and explains a log as XML; only reading, no rights; no user interface of its own.
- 'PackageCheck' 0.1: chapter 8, reads an app package ( MSIX, APPX ): who, rights in words, signer, and every block of 64 KB computed again; only reading, no rights; no user interface of its own. The two samples lie in `SamplePackages` next to the program.
- 'ManifestReader' 0.1.2: chapter 9, reads the manifests embedded in a program or library ( resource type 24, the file loaded as data only ), asks Windows on this computer with `CreateActCtx` whether it accepts each of them, and explains them in words; a prefix used without being declared is read all the same and named, a DTD is refused; only reading, no rights; no user interface of its own.
- 'UiTree' 0.1.2: chapter 10, reads the element tree of a window through UI automation ( control view, as `inspect` ), names what a screen reader cannot tell ( usable without a name, an automation id twice, a menu item without an access key ), and records the changes of the focus in one program for a while ( the same element again within 50 ms counted, not shown; others only counted ); must not run on the thread of the window it reads; no user interface of its own.
- 'EventWatch' 0.2.0: chapter 11, reads the events of the own `EventSource` and of the .NET runtime ( garbage collection, exceptions ) inside the program with an `EventListener` for a while, shows a line for the own events, exceptions and garbage collections and counts the rest; explains `tracelog` and lists the sessions it may see ( `tracelog -l`, only reading ); no rights; no user interface of its own.
- 'ShaderCheck' 0.2.0: chapter 12, compiles a compute shader with `fxc` ( DXBC ) and `dxc` ( DXIL ) of the Windows SDK, only after their signatures were found valid ( on request with one more switch and the listing ), reads the parts of the containers, runs the shader through Direct3D 11 on the graphics card and on WARP ( own COM calls, no package ) and compares the results bit by bit with two roundings and one rounding on the CPU; no rights; no user interface of its own.
- 'D3D12Check' 0.2.1: chapter 12b, the shader in five forms ( DXBC and DXIL, with and without `precise`, `-Gis` ) through Direct3D 12 on every graphics card and on WARP ( own COM calls, places counted from the headers, sizes of the structures checked first ), compared with the CPU as in ShaderCheck; no rights; no user interface of its own.
- 'MainWindow' 0.7.1 and 'App' 0.1: the demo, one menu for every chapter. All versions are shown at the start; closing waits for 3d.
- 'app.manifest' 0.1: embedded into the program; execution level `asInvoker`, Windows 10 and 11, DPI per monitor ( `PerMonitorV2` ); not in `WprHelper`.
- Package number 0.9.1 ( `Version` in the project file ). Every source file carries its own number in its head, also the XAML and project files.
- .NET 11, `net11.0-windows10.0.26100.0` ( release 11.0.0 ). The Windows part comes from the package `Microsoft.Windows.SDK.NET.Ref`, which the .NET SDK fetches by itself.
- Chapters 3, 4 and 5 need the Windows SDK ( `signtool`, `makecat`, `cdb`, and for chapter 5 the Windows Performance Toolkit with `wpr` and `wpaexporter` ); without it they say so. Chapter 6 needs only the report; the kit that writes it is part of the Windows SDK. Chapter 7 reads the registry and the logs without the SDK; `appverif.exe`, which writes them, is part of it. Chapter 8 reads a package without the SDK; `makeappx` and `makepri`, which write it, are part of it. Chapter 9 reads a manifest without the SDK; `mt`, which writes it, is part of it. Chapter 10 reads its window and records the focus without the SDK; only 'Start inspect' needs it. Chapter 11 reads its events without the SDK; only the explanation of `tracelog` needs it. Chapter 12 needs the SDK for `fxc` and `dxc`; the devices are shown without it. The project allows unsafe code for the function pointers of chapter 12. Chapter 12b needs Direct3D 12 ( Windows 10 and 11 have it, by the documentation of Microsoft, not measured here; feature level 11_0 at least, the constant of the demo ) and the same two compilers. Chapter 4 takes `cdb` from WinDbg ( package of Microsoft ) instead, when it is installed.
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

State 04.12.2026 to 09.12.2026 ( chapters 3c and 3f ), same computer, without administrator rights where noted.

|What it checks and why|How|Result|
|-|-|-|
|3c: the signed copy must show 'not trusted', a copy with one changed byte 'changed after signing', the key must not be exportable, a second run must not make a second certificate, deleting removes certificate and key|test program, checked also against the file itself|as expected|
|3c: signtool stopped by a time limit must be gone afterwards|test program, a long-running program with a limit of 1 s|stopped after about 1 s, nothing left|
|3c: started as `dotnet Windows-Hello-Demo.dll` the demo must sign its own program, not `dotnet.exe`|UI automation|own program signed|
|3f: program and DLL listed and 'not trusted', changed copy and definition 'not listed', the catalog checked independently ( signer, no time stamp ) and with `signtool verify /pa /c`|test program|as expected|
|3f: unsigned catalog, catalog without the program, catalog with a changed hash entry, missing, locked file, path with umlauts and spaces|test program|as expected, clear message|
|3f and 3a: a catalog with one changed byte in its signature must show 'NOT valid', not 'not signed'; a catalog without a signer, the unsigned demo and a file that only begins like a signed message ( a script beginning with '0', so that Windows asks the demo ) must stay 'not signed'|test program; the same test against the version before must fail there|as expected; the version before fails exactly there|
|3f: copying fails half-way ( second copy locked ): no copy may stay behind; without the lock everything as usual|test program; the same test against the version before must fail there|as expected; the version before leaves the first copy behind|
|3f: a copy that is in use cannot be deleted again: it must be named once in the report and removed later by 'delete'|test program; the same test against the version before must fail there|as expected; the version before names the reason twice|
|3f: the report names the test certificate, 'created now' on the first run, 'already there' on the second|test program and UI automation|as expected|
|3f, with the parts of 3c it uses ( make the certificate, sign, delete ), without administrator rights|test program started over the Explorer and as a scheduled task of a normal user|same results|
|3c as a whole, without administrator rights|test program as a scheduled task of a normal user, report read from its file|as expected, nothing left|
|chapter 3 before and after the change of 08.12.2026|test program, all lines compared|same, except the version line|
|3a: a copy of a file that only a catalog of Windows knows, signed with the test certificate: 'not trusted' and the valid catalog beside it; the same with one byte changed in the signature value: 'valid' from the catalog and the broken signature beside it; one byte changed in the content: 'changed', nothing beside it|test program, checked independently ( `SignedCms`, `signtool verify /pa` and `/pa /a` ); the same test against the version before must fail there|as expected; the version before names neither|
|3a: a program in no catalog with one byte changed in its signature value must show 'NOT valid', the unsigned program 'not signed'|test program; the same test against the version before must fail there|as expected; the version before says 'not signed'|
|3a, 3c: a certificate that has already expired, and one that expires after signing|test program, waits until it has expired|signtool refuses the first; the second shows 'not trusted' before and after|
|chapter 3 in the menu '3: Signatures (signtool)': sign a copy, catalog, check four files through the real file dialog, cancel the dialog ( no new line, menus free again ), delete; nothing left|UI automation, without administrator rights; the same test against the version before must fail there|as expected; the version before fails only at the two answers side by side|
|chapter 3 before and after the change of 08.12.2026, second change|the three test programs of chapter 3, all lines compared|same, except thumbprint and key name ( new every run )|
|which check goes to the internet: the demo, `signtool verify`, `signtool sign` with and without a time stamp|test program watching the TCP connections of every process ( every 5 ms ) and the `CryptnetUrlCache`; a connection of the time stamp as proof that the watch sees one|demo: none; verify: OCSP of the whole chain the first time, nothing the second; sign: none, with a time stamp one|
|3b: a signed program of another company ( stored check without the network, online with network and fetched answers, second time without ), an unsigned program ( no 'checked' ), the test copy ( 'not trusted', no 'checked' )|test program watching the network; the same test against a version without the revocation flags must fail there|as expected; that version still says 'checked' and fails only at the network|
|3e: time stamp of today in the check, copy `-stamped`, one connection of signtool to port 80; an address where nothing answers: clear message, 'not signed'; 3c still without time stamp and connection|test program watching the network; the same test against a version without `/tr` must fail there|as expected; that version fails at 5 checks|
|3b and 3e in the menu: three files through the real file dialog with 3b ( another company, a file of Windows in a catalog, the test copy ), 3e after 3c, delete removes both copies|UI automation, without administrator rights; the same test against the version before must fail there|as expected; the version before fails at the missing item 3e|
|3b reports per certificate ( R10b ): without the online check 0 checked, with it all ( DigiCert chain of Adobe, also from stored answers ); a certificate expired in 2016 with a time stamp: 'valid', but 'NOT confirmed', `0x80092013` for its own certificate|test program, the end of validity read independently of the demo; the same test against a version without the revocation flags must fail there|as expected; that version now fails at the sentence ( 4 checks ), not only at the network|
|3d ( R11 ): the six copies as in the table of 3d; before and after 'chain incomplete'; exactly two dialogs of Windows, both naming the thumbprint, answered 'Yes' by the test only then; the log read on its own; no test CA, no certificate, no copy and no folder left ( stores read independently )|test program as a scheduled task of a normal user|as expected|
|3d: 'No' in the dialog of Windows: nothing trusted, the reason named, 'NOT added' in the log, nothing left|test program|as expected|
|3d: a version that does not take the CA out again, and one whose revocation list is empty|the same test against both|the first fails at 7 checks ( one CA left; **Update 08.12.26:** it was removed by 3d itself in the next case, logged 'left over, removed', not by the test ), the second at 'revoked'|
|3d in the menu without the finger ( time limit ): nothing trusted, no dialog of Windows, log unchanged|UI automation|as expected|
|3d in the menu with the finger: six copies 'as expected', two dialogs of Windows answered only because they named the thumbprint shown, three lines in the log, nothing left|UI automation, the finger given by hand|as expected|
|3d closed while it waits ( R11b ): the program ends only after the trust was removed, both dialogs with the thumbprint, 'added', 'removed', 'removal checked: 0' in the log, no CA, no certificate, no copy left|UI automation, the finger given by hand; the same test against the version before must fail there|as expected; the version before ended at once and left 1 CA, 6 certificates and 6 copies|
|3d with two broken connections to its revocation list before any check ( R11b ): both counted, all six copies as expected|test program; the same test against a version without the catch per connection must fail there|as expected; that version stops answering, and 'revoked' then shows 'valid' ( 5 checks )|
|3d removes a test CA and a certificate with its key left by an earlier run, and logs 'left over, removed' ( R11b )|test program, the key looked up before and after|as expected|
|3d closed right after 'Yes' to the question of Windows to trust the CA ( R12 ): the program ends only after the trust was removed, both dialogs with the thumbprint, 'added', 'removed', 'removal checked: 0' in the log, no CA, no certificate, no copy left|UI automation, the finger given by hand; the test waits until the question of Windows is gone before it closes; the same test against the version before must fail there|as expected; the version before ended at once and left 1 CA, 6 certificates and 6 copies ( 4 checks )|
|3d closed while it waits, then 'No' when Windows asks to remove the trust ( R12 ): the program still ends, the log says 'NOT removed' and 'removal checked: 1 test CA left', the CA stays|UI automation, the finger given by hand|as expected; the CA was removed afterwards by the test program|
|the same with 'Yes' instead of 'No' ( D5, counter test of the row above )|UI automation, the finger given by hand|the three checks of the 'No' case fail as they must ( no 'No' given, no 'NOT removed' in the log, no CA left ); nothing left|
|the CA left after 'No' removed through 'Delete' in 3c ( D5 ): 'Left over from 3d: 1 removed ( ok )', 'left over, removed' with its thumbprint in the log, no CA, no certificate left|UI automation, without the finger ( Delete does not ask for it ); Windows asks, the test answers only the dialog with the thumbprint of the CA that was left; the same with 'No' must fail|as expected; with 'No' 3 checks fail ( 'stays in CurrentUser\Root', 'left over, NOT removed', the CA stays )|
|3d closed while the question of Windows to trust the CA is still open, then 'Yes' ( D5 ): the program says 'Stopped while Windows asked: no checks, the trust is removed now.' and ends only after the trust was removed; 'added', 'removed', 'removal checked: 0' in the log, nothing left|UI automation, the finger given by hand; the window is closed while the question is open ( closing took 3 ms, the question stayed open )|as expected; there is no version without this case to test against|
|3b: places of the fields in the chain structures against the Windows headers ( 64 bit ); the sentence for a signer that is a root itself, for 2 of 2, 1 of 2 and no chain|test program; a version reading fixed offsets as before must fail there|as expected|
|3b: a file of Windows with a broken own signature, online: valid from the catalog, the broken signature and the revocation sentence beside it; a 32-bit DLL with an embedded signature is recognised, with the entry removed it is not|test program|as expected|

State 08.12.2026 and 09.12.2026 ( chapter 4 ), same computer, without administrator rights, as a scheduled task of a normal user.

|What it checks and why|How|Result|
|-|-|-|
|a dump left behind by an earlier run is removed at the start and named; another file in the folder stays; an old dump in use stays and is named|test program; the same test against the version before must fail there|as expected; the version before leaves the old dump and names nothing|
|a time limit below one second is named in milliseconds|test program, limit 1 ms|'1 ms'; the version before said '0 s'|
|`cdb` and ClrMD agree on the top of the writing thread: ClrMD shows `PssCaptureSnapshot`, the first frame of `cdb` lies in `ntdll`|test program|as expected|
|time limits of 1 ms to 5 s while `cdb` reads the dump: dump deleted, no `cdb` left|test program, six runs|deleted every time, no `cdb` left; `cdb` showed 1 to 4 lines for the same call|
|one menu for every chapter, with its number and in order; chapter 3 holds the four signature items and not the debugger; while the dump runs all chapter menus are disabled, afterwards enabled again; the demo ends when closed|UI automation in the real demo, two runs; the same test against the version before must fail there|as expected; the version before shows 'File, Hello sign-in, Windows Hello, Windows SDK'|
|choice of `cdb` ( R12b ): WinDbg first; without it, or with its path missing, the one of the Windows SDK; with no candidate none|test program, the list of candidates given by the test|as expected|
|without the symbol server: `cdb` of WinDbg, its version named, no connection of `cdb` or the program, no symbol cache|test program watching the TCP connections ( every 5 ms )|as expected, 0 connections|
|with the symbol server, cache empty: the cache grows, `cdb` names only `msdl.microsoft.com`, all connections on port 443, the report says 'not signed'; then two more looks; delete removes all files, a second delete finds none|test program watching the TCP connections; the security program's log counted before and after|first look 22 connections, 8 files, 157 MB; the next two from the cache in about 1 s, 0 connections; deleted; no new message. In the run before the second look fetched 2 more files ( cause not found )|
|chapter 4 has three items, all enabled again after a look; the report names the WinDbg `cdb` and 'without the symbol server'; 'Delete the symbol cache' in the menu reports its result|UI automation in the real demo; the same test against the version before must fail there|as expected; the version before fails at the missing items|
|counting the results of the symbol server ( R12c ): found, not on the server ( 404 ), failed with its code; at least as many found as symbol files in the cache; the report names every failed code|test program on parts of real `cdb` output ( a download, a 404 ) and with another code; a real look; a copy without `-n` must fail|as expected: first look 7 found, 0 not on the server, 0 failed, 7 symbol files ( 157 MB ), the next two looks 0.6 s, 0 connections. The copy without `-n` found 5 for 6 files; in that run one request failed with `0x80072EE2` ( time-out of WinHTTP ) and the second look fetched more, as in the unexplained run above ( one run each, so the time-out as its cause is an assumption )|
|a folder in the symbol cache without access ( R12c ): counting does not fail, it gives 0 and the reason; a look says so before and after and still ends with its report; with access back it counts again|test program, access to the folder denied for this user; a copy with the old counting must fail|as expected; the copy fails with 'Access … is denied'|
|`cdb` did not run ( R12c ): the report says so and no longer 'cdb ran 0.0 s'|test program on a report it builds itself; a copy without this check must fail|as expected|
|the symbol server item in the real demo ( R12c ): menus disabled during the look and enabled after it, the report names the cache, the counts and that the server redirects; the cache is filled; 'Delete the symbol cache' removes it|UI automation in the real demo, cache empty before; the same test against the version before must fail|`cdb` ran 162 s, 15 files ( 205 MB, more modules than the test program ), 14 found, 1 not on the server, 0 failed; deleted through the menu. The version before fails at the counts and at the redirect|
|time limit with the symbol server ( R12d ): the requests up to the stop are counted, the report says 'stopped at the time limit' and 'until the stop'; without readable output 'not counted' and no number|test program on reports it builds itself, and a real look with an empty cache and a limit of 20 s; a copy that counts nothing after the stop must fail|as expected: stopped after 20.1 s, 2 found, 4 files ( 22 MB ) in the cache. The copy showed '0 found' with the same 4 files|
|'Delete the symbol cache' on a cache it cannot count ( R12d ): 'not counted' and the reason instead of '0 files left'; the folder stays; readable again, it counts and deletes|test program, a folder in the cache with access denied; a copy that ignores the reason must fail|as expected; the copy says '0 files left'|
|'symbol requests' instead of 'symbol files' ( R12d )|test program and UI automation in the real demo; the version before must fail|as expected: real demo 156 s, 21 files ( 243 MB ), 20 found, 1 not on the server, 0 failed; the version before fails only at this word|
|reading the output of `cdb` fails ( R12e ): no exception, 'its output could not be read' and 'not counted' instead of 'cdb did not run'; a failed error output alone does not stop the counting|test program on prepared readings ( both read, error output failed, output failed, both failed, output still reading ); a copy without catching the exception must fail|as expected; the copy fails at the three failed readings ( 3 checks )|
|reading the output of a tool in chapter 3 fails ( R12f ): no exception, 'output could not be read' instead of 'could not run'; a failed error output alone keeps the success line; output still reading: 'not complete' as before|test program on prepared readings; a copy with the old wait must fail. Signing, the time limit ( `ping` stopped after 1 s ) and the catalog with the real tools, and chapter 3 through the real demo|as expected; the copy fails at the two failed readings ( 2 checks ). The real tools give the same lines as before|
|`cdb` ended by itself, its output not readable ( R12f ): 'not counted, the output of cdb could not be read', not 'stopped'|test program on a report it builds itself; a copy with the old sentence must fail|as expected; the copy fails at this check|
|reading the output of a tool fails while its error output is still reading ( R13 ): 'not complete' goes before 'could not be read'|test program on prepared readings|as expected|

State 09.12.2026 ( chapter 5 ), same computer, built from commit `7345095`; the DLL in the test folder compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|the profile for `wpr` names only the provider of the demo, no kernel; the profile for `wpaexporter` made from the installed catalog without filter, grouping and sums; a catalog with one filter or one sum less is refused with the count|test program, without administrator rights|as expected|
|reading the table: only lines of the demo, a text with a comma whole, the time with a German comma and with a point, a line that cannot be read counted; a missing column or an empty table refused|test program on a table made like a real one|as expected|
|`WprHelper` without administrator rights refuses and says why; a wrong argument and no pipe end it ( exit codes 2 and 3, the latter after its 10 s )|test program, without administrator rights|as expected|
|the whole way with administrator rights: three events there, three back in order with the answer of the work; folder only for Administrators and SYSTEM, deleted afterwards; `wpr` no longer recording; no `WprHelper` left|test program as a scheduled task with administrator rights ( so without the question of Windows )|as expected; `wpr` started in about 100 ms, stopped in about 0.5 s, `wpaexporter` 6 to 7 s, 7.5 s in all|
|no 'stop' from the demo: `WprHelper` stops after its 10 s, still three events, nothing left|the same|as expected. The first version hung here for 120 s ( its pipe was synchronous: the open read held back every write ); measured, corrected, run again|
|a recording of another program runs already: no recording, the reason named, that recording still runs afterwards|the same, the test starts and ends the other recording itself|as expected|
|copies with one protection taken out must fail: without the check for a running recording, without the filter on the own provider, without deleting the folder, with a third rule on the folder|the tests above against each copy|each fails ( 1, 3, 3 and many checks ). A copy without the line that blocks inherited rules does not fail: on this computer Windows gave the new folder no inherited rules even without it ( measured ), so the line stays as stated intent|
|chapter 5 in the real demo: the finger, Windows asks for `WprHelper` ( 'unknown publisher' ), 'Yes': three events, the work 'available', folder deleted; again with 'No': 'the administrator rights were not given'; afterwards no `WprHelper`, no folder, `wpr` not recording, the menus enabled|by hand ( the finger and the question of Windows ), the text read from the window by UI automation; the logs of the security program searched for `WprHelper`, `wpr` and detections|as expected; the security program logged nothing about them|

**Update 09.12.26 ( R14 ):** state 09.12.2026, same computer, built from the commit that adds these lines into an empty folder.

|What it checks and why|How|Result|
|-|-|-|
|`WprHelper` is one single file: next to the demo only `WprHelper.exe` ( and its `.pdb` ), no `WprHelper.dll`, no `.json`|the build folder listed; the same build checked by the test program|as expected, 132 KB|
|signed and valid: recorded, the report names the signer; not signed: recorded, the report says so|test program as a scheduled task with administrator rights, a copy signed with the key of this computer and the unsigned build|as expected|
|signed, one byte changed afterwards: refused before Windows would ask, no work, no event|the same, the test changes the byte and checks first that the copy counts as changed|as expected, refused after 24 ms|
|a `WprHelper.dll` or `WprHelper.runtimeconfig.json` next to a valid `WprHelper`: refused, the file named|the same, the test puts the file there|as expected|
|a copy of the demo without this check must fail|the tests above against that copy|it fails ( 6 checks ). The changed file then really ran with administrator rights for 11 s: the byte changed lay where it did not break the program|
|the cases of the table above again ( profiles, table, `WprHelper` without rights, the whole way, no 'stop', a running recording )|test program, without and with administrator rights|as expected|
|chapter 5 in the real demo with the single file, not signed: the finger, Windows asks, 'Yes': three events, the work 'available', the report says 'not signed'; afterwards no `WprHelper`, no folder, `wpr` not recording|by hand, the text read from the window by UI automation|as expected; 29.5 s in all with the two questions, `wpaexporter` 10.5 s this time|

State 09.12.2026 ( chapter 6 ), same computer, without administrator rights, built from the commit that adds these lines into an empty folder; the DLL in the test folder compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|the two real reports: overall result, 17 PASS / 6 WARNING and 20 PASS / 3 WARNING, the numbers of the warnings, the measured causes for 12, 7 and 2; compared: exactly 2, 7 and 12 from WARNING to PASS; a report compared with itself: nothing changed|test program on the original reports|as expected|
|the copies in `CertReports` have the same result per test as the originals and contain nothing of the user or the computer; the same search finds something in the originals|the same|as expected|
|an English report ( names replaced ): the explanations and the comparison with the German one stay right|the same, report made by the test|as expected|
|the names and descriptions in both real reports are those of the language file of the kit ( `de-de`, entry `T<number>` ); shifted by one number none fits; an English report with the names of `en-us`: explained and compared right|the same, the language files of the installed kit read|23 of 23 in both reports, 0 shifted; as expected|
|an unknown number, a missing result, a number twice, a test without a number, FAIL, an overall result that does not fit the tests, no overall result, a report without tests, more than 10 messages, a test in one report only|the same, reports changed by the test|as expected|
|the explanations of tests 6 and 16 follow the description of the kit ( 'installation', 'AppVerifier' ), the one of test 12 does not claim what was not measured|the same|as expected; 'CertReport' 0.1 fails exactly these checks and the two on a missing overall result and on a report without tests ( 8 checks )|
|refused with a clear message: a broken file, an empty one, one over 50 MB, a missing one, another kind of XML, a DTD ( an external entity in an attribute and in the content, an internal one, an entity bomb ); the content of the file named by the external entity appears nowhere|the same|as expected; the bomb refused in a few ms|
|the real report of the package: 24 tests, 11 optional, 22 PASS, 88 FAIL, 92 WARNING, overall WARNING without a note ( counted with all tests as required it would be FAIL ); the kind of app and the optional tests named; 'measured here' for 88 and 92, the note under the PASS of 46, none under the PASS of 2; the report with PerMonitorV2: overall PASS although 88 failed, compared with the first exactly 92 from WARNING to PASS|test program on the original reports of the package|as expected|
|an installer compared with a package: the note on two kinds, 21 tests only before and 22 only after in one line each, of the 2 tests in both only 2 changed, no line with 'missing'; a package compared with itself: nothing changed|the same|as expected|
|the copy `package.xml` has the same result per test, overall result, kind and optional tests as the original and contains nothing of the user or the computer ( no publisher, no publisher id ); the same search finds the publisher, the computer, the publisher id and Secure Boot in the original|the same|as expected. The first search for 'Verbund' also found 'verbundenen' in a German message of the kit; the test now looks for the whole name of the certificate|
|the explanations: 'measured here' only for 88 and 92, a note for 46, nothing made up for the other 19 new tests|the same|as expected|
|copies with one protection taken out must fail: tests matched by name instead of number, DTD allowed, WARNING read as PASS, optional tests counted|the tests above against each copy, and the unchanged source as a control|each fails ( 7, 4, 28 and 4 checks; the last one exactly in the cases of the package ); the control passes. With the DTD allowed .NET still refuses the entity in an attribute and stops the bomb by its own limit, so the internal entity and the one in the content were added: with the DTD allowed they are read|
|the menu in the real demo: version line, the six chapter menus in order, explain `before.xml` from the folder next to the program, cancel the dialog ( nothing written, menus enabled ), a broken file ( error line ), compare before and after ( the dialogs ask BEFORE and AFTER, three tests changed ), cancel the second dialog, compare with a broken second file ( error line, menus enabled ), explain `package.xml` ( kind, optional tests, no note, publisher replaced ), compare `before.xml` with `package.xml` ( two kinds )|test program with UI automation, the file dialogs filled through Win32|as expected; each report shown in under half a second|

State 09.12.2026 ( chapter 7 ), same computer, the tests without administrator rights, built from the commit that adds these lines into an empty folder; the DLL in the test folder compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|the real log of the probe: one session, one stop `0x300`, layer Handles, Error, the text, 4 parameters, 12 lines of stack, explained with what was measured; the real log of the demo: one session, no stop, with the sentence on the counter test|test program on the logs in `VerifierLogs`|as expected|
|all logs exported in this chapter: the 9 of the kit without a stop, the four runs of the probe with 0, 1, 1 and 0 stops|the same, on the logs kept in the journal|as expected|
|the two logs in `VerifierLogs` are the exported ones byte for byte and contain nothing of the user or the computer; the same search finds the user in the log of `cdb`|the same|as expected|
|switched on as measured ( `GlobalFlag` 0x100, `VerifierDlls`, `VerifierFlags`, layers Core, Handles, Heaps ); only the flag, only the libraries, the flag with the highest bit set: on; another bit, a flag that is no number, only a `Debugger` value, the global settings of the verifier: not on; keys without value listed, more than 40 shortened|the same, keys built by the test|as expected|
|the real registry: as many keys as `reg.exe query` counts, switched on for no program, `dotnet.exe` and `msiexec.exe` without value, the two deleted keys of this chapter gone|the same, read without administrator rights|93 keys; as expected|
|the folder of the logs: only names `<program>.<number>.dat`, newest first, one and two logs per program, a missing folder|the same, files made by the test|as expected|
|refused with a clear message: a missing file, an empty one, a broken one, a DTD with an external entity and an entity bomb ( the content of `win.ini` appears nowhere ), a report of chapter 6, a root `logfile` without the namespace, a file over 50 MB; a stop without a readable number named, an unknown number shown with the text of the verifier, an explanation for no number but `0x300`, more than 12 lines of stack, a log without a session, two sessions|the same, logs made by the test|as expected|
|copies with one protection taken out must fail: DTD allowed, `GlobalFlag` ignored, namespace not checked, an explanation for every number, a missing value read as -1|the tests above against each copy, and the unchanged source as a control|each fails ( 2, 1, 1, 2 and 3 checks; the last one also with the real registry: 66 programs 'switched on' ); the control passes|
|the menu in the real demo: version line, the seven chapter menus in order, the settings ( registry read, keys without value, the folder of the logs ), explain `handle-closed-twice.xml` from the folder next to the program, cancel the dialog ( nothing written, menus enabled ), a broken file, `demo-no-stop.xml`, a report of chapter 6 ( error line naming the root and `-logtoxml` )|test program with UI automation, the file dialogs filled through Win32|as expected|
|chapter 6 again, with the seventh menu in the order of the menus|the test program of chapter 6|as expected|

State 09.12.2026 ( `app.manifest`, package 0.6.9 ), same computer, built from the commit that adds these lines into an empty folder; the DLL in the test folder compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|the manifest is in the program: `asInvoker`, `PerMonitorV2`, the id of Windows 10/11; the build of 0.6.8 has only `asInvoker` ( the one the SDK embeds ); `WprHelper.exe` has no `PerMonitorV2`|the built files searched|as expected|
|the kit on a signed installer of 0.6.8 and of 0.6.9|App Certification Kit, run with administrator rights; the kit uninstalls without `/qn`, so Windows Installer asks 'Do you really want to uninstall?'; 'Yes' was clicked through Win32 ( `BM_CLICK` )|only 64 and 65 changed, both to PASS; afterwards program, folder and entry gone|
|the tests of chapters 6 and 7 with the manifest in the program|the two test programs above|as expected ( the same counts as before )|

Not tested with the manifest: how the window looks on a scaled screen or moved to a screen with another scaling.

State 09.12.2026 ( chapter 8, package 0.6.10 ), same computer, without administrator rights, built from the commit that adds these lines into an empty folder; the DLL in the test folder compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|the two samples: who, no program, two rights in words, not signed, 5 blocks match; the broken one: only the logo, CRC32 of the ZIP; both contain nothing of the user or the computer|test program on `SamplePackages`|as expected|
|the demo packed and signed by `makeappx` and `signtool`: signer, validity, thumbprint, 505 blocks match; the library changed and written again: exactly block 1 of the library|the same, on the packages kept outside the repository|as expected|
|the counter test with the tool of Microsoft: `makeappx unpack` on the sample and on the demo package, every unpacked file the same as the one the test read ( 5 and 27 )|the same|as expected|
|blocks at their edges: files of 0, 1, 65,536, 65,537 and 3 × 65,536 bytes; a change in the first, a middle and the last block; a file longer and shorter than the block map; a missing file, a file not in the block map, a name with a space and a folder; the ZIP checksum alone wrong ( counter test without ), a large file with a changed block and a wrong checksum ( both in one line )|the same, packages built by the test|as expected|
|refused with a clear message: a missing file, an empty one, text, a bundle, no block map, no manifest, a broken block map, a DTD, another root, a name twice; a signature without `PKCX` and a broken one named, another hash method named and not checked; unknown rights said to be unknown|the same|as expected|
|copies with one protection taken out must fail: the last block not checked, only the first block, longer files ignored, shorter files ignored, missing files ignored, names not decoded, files outside the block map ignored, own parts not left out, every hash method checked, a name twice allowed, the damage of the ZIP dropped, DTD allowed|the tests above against each copy, and the unchanged source as a control|each fails ( between 1 and 21 checks ); the control passes|
|the menu in the real demo: version line, the eight chapter menus in order, `Sample.msix` from the folder next to the program, cancel the dialog ( nothing written, menus enabled ), `Sample-broken.msix`, a file that is no package ( error line ), the signed demo package|test program with UI automation, the file dialogs filled through Win32|as expected; each package shown in under a second|
|chapters 6 and 7 again, with the eighth menu in the order of the menus|the test programs of chapters 6 and 7|as expected|

State 10.12.2026 ( chapter 9, package 0.7.0 ), same computer, without administrator rights, built from the commit that adds these lines into an empty folder; the DLL in the test folder compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|the demo itself: one manifest `#1`, its bytes exactly those of `app.manifest`, its content the same as what `mt -inputresource` gives; in words `asInvoker`, Windows 10 and 11, both DPI settings|test program|as expected|
|the counter test with the tool of Microsoft on real files: `WprHelper.exe` ( the default manifest of the .NET SDK ), `notepad.exe`, `regedit.exe`, `mmc.exe` ( two manifests ), a DLL with a manifest `#2` ( the first one found in System32 ): every manifest the same as the one `mt` gives, in content|the same|as expected; `mt` never gives the same bytes|
|`changepk.exe` ( `requireAdministrator` ): `mt` refuses it, the demo reads it with a note on the prefix `asmv3`|the same|as expected. The first version of the demo refused it like `mt` and said Windows would refuse the program, which is wrong; found by this test|
|no manifest: `kernel32.dll` ( `mt` fails too, exit 31 ), and 'no manifest' kept apart from a manifest that says little|the same|as expected|
|refused with a clear message: a missing file, an empty one, text, a locked file ( and readable again when the lock is gone )|the same|as expected|
|a manifest with an unknown Windows version, `requireAdministrator` and `uiAccess` true, written by `mt -outputresource` into a copy of the demo and read back|the same|as expected|
|without a file: no execution level, no Windows version, no DPI; unknown values; broken XML; a DTD that would hide `requireAdministrator` in an entity ( refused, not shown ); prefixes used without being declared, next to a declared one and `xml:lang` ( only the undeclared ones named ); UTF-16 and UTF-8 with and without byte order mark; the DPI settings alone and with an unknown first value; other settings; Common-Controls 6; the resource numbers 2, 3, 7 and a name; one and four manifests; all five known Windows versions|the same|as expected|
|copies with one protection taken out must fail: a wrong GUID for Windows 10 and 11 and a wrong name for Vista, 'no manifest' treated as an error, the byte order mark not taken off, every manifest numbered 1, the whole DPI list taken as one value, `uiAccess` true not explained, `#2` called a program, text files not named as such, empty files not named as such, own DPI settings listed as other settings, an unknown word for `requireAdministrator`, DTD allowed, undeclared prefixes not read, `xml` and `xmlns` taken as prefixes, declared prefixes named as undeclared|the tests above against each copy, and the unchanged source as a control|each fails ( between 1 and 4 checks ); the control passes. A first run found one copy that passed ( `xml` and `xmlns` ), because no test manifest had a declared prefix; the test was added|
|the menu in the real demo: version line, the nine chapter menus in order, this program ( words and XML ), `kernel32.dll` ( no manifest, no XML ), cancel the dialog ( nothing written, menus enabled ), a file that is no program ( error line ), `changepk.exe`|test program with UI automation, the file dialogs filled through Win32|as expected; each file shown in under two seconds|
|chapters 6, 7 and 8 again, with the ninth menu in the order of the menus|the test programs of chapters 6, 7 and 8|as expected|

State 10.12.2026 ( chapter 9 looked at again, package 0.7.1 ), same computer, same way. A review of chapter 9 found that the sentence 'Windows itself starts the program' about `changepk.exe` was not measured, that the second reading depended on the English text of an error, that UTF-16 without a byte order mark was read as UTF-8, two wordings, and the sizes 1,858 and 1,112 bytes, which were not those of the run ( 1,898 and 1,136 ).

|What it checks and why|How|Result|
|-|-|-|
|Windows accepts the manifests of the demo, `WprHelper.exe`, `notepad.exe`, `regedit.exe`, `mmc.exe` ( both ), `changepk.exe`, the DLL with `#2` and the copy written by `mt`|`CreateActCtx` through the demo, test program|as expected, all accepted|
|the counter test: a copy of the demo with a broken manifest ( `</assembly>` changed, same length ) must be refused, with the reason of Windows and its error number; and a copy with the level `asInvokeX`|the same|both refused ( side-by-side configuration not valid ); the second one was a finding of this run|
|a manifest without a file gets no line about Windows; UTF-16 little and big endian without byte order mark; a resource with a name called a name|the same|as expected|
|copies with one protection taken out must fail ( the 16 above, the one for the prefixes changed to the new way, and six new: every refusal reported as accepted, a manifest without a file reported as accepted, the two UTF-16 checks without byte order mark taken out, a name called a number, `CreateActCtx` asked without the resource )|the tests above against each copy, and the unchanged source as a control|each fails ( between 1 and 7 checks ); the control passes|
|the menu in the real demo, now also the line 'Windows accepts … yes' for this program, and chapters 6, 7 and 8 again|the test programs|as expected|

State 10.12.2026 ( chapter 9, second look, package 0.7.2 ), same computer, same way. The review found that the line about Windows said more than was measured ( it holds for this computer only ), that the appendix called every file of the table accepted although `kernel32.dll` has no manifest, and that the click test checked the line about Windows for the demo only, not for `changepk.exe`. Wording and README changed; 32-bit files stay out of scope ( the demo is for 64-bit programs ).

|What it checks and why|How|Result|
|-|-|-|
|the line 'Windows on this computer accepts …' in all cases above, and in the real demo for this program and for `changepk.exe`|the test programs|as expected|
|counter test: the new click test against the demo of the round before ( old wording ) must fail exactly there|the click test|fails exactly at the version line, this program and `changepk.exe`|
|copies with one protection taken out ( the 22 above ) and chapters 6, 7 and 8 again|the test programs|each copy fails, the control passes; chapters 6 to 8 as expected|

Not tested: that the second reading works on a computer whose .NET gives its messages in another language ( .NET 11 brings no translated messages for `System.Xml`, here they are always English ); another encoding named in the XML declaration.

State 10.12.2026 ( chapter 10, package 0.7.3 ), same computer, without administrator rights, built from the commit that adds these lines into an empty folder; the DLL in the test folder compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|one line per element: indentation, name in quotes, cut after 40 characters ( exactly 40 kept ), line breaks and spaces at the edge taken out, id, key, `focusable`|test program|as expected|
|the three findings with their counter cases: a button without a name ( also only spaces ), a pane that takes the focus without a name, but not one that does not, a text without a name is no finding; a menu item without an access key, but not one with a key, a button or a menu bar; an id twice and three times, but not `a` and `A`, not empty ids|the same|as expected|
|the words: heading, indentation of elements and findings, the result line with one and more elements and findings, and the limit of 2,000 elements ( reached and not reached )|the same|as expected|
|a real WPF window inside the test program ( a menu with and without access key, a button with and one without a name, two text boxes with the same id ): the tree read by the demo's class the same as an own reading of the test with another method of UI automation ( `FindAll` instead of `TreeWalker` ), and its findings|the same|as expected, 17 elements; the access key of `_Datei` is `Alt+D`|
|the focus in that window moved to three elements: recorded in order; the counter test with another process number gives no line but counts the events; stopped early, what was recorded is kept|the same|as expected; every change arrived twice in the same process|
|copies with one protection taken out must fail: names cut one character too early, line breaks kept, buttons not counted as usable, elements that take the focus not counted, names of spaces counted as names, access keys checked on menus instead of menu items, an id three times needed, ids compared without case, empty ids counted, indentation halved, `focusable` left out, the limit of elements reported one too late, '1 findings', children put at the depth of their parent, only the first child read, other programs recorded instead of this one, other programs not counted, a stop losing the events, elements indented like findings, access keys not read|the tests above against each copy, and the unchanged source as a control|each fails ( between 1 and 7 checks ); the control passes. The clock starting only after the handler is registered cannot be seen inside one test process ( the copy without it passed ); it is checked by the click test only|
|the menu in the real demo: version line, the ten chapter menus in order, the tree of the demo the same as the reading of the test from outside ( before the click; after it the scroll bar had two more buttons ), the finding for the menu bar, no finding about access keys, the items of the submenu only while it is open|test program with UI automation|as expected, 42 elements, 7 findings|
|the focus recorded by the demo while the test moves it over three menus, and at the same time by the test from outside|the same|as expected; in the demo every change twice, from outside once; the result line says 10 s|
|`inspect` started and found as a new process, then closed by the test; started directly ( without the shell ) it must be refused|the same|as expected; a window message did not close it within 10 s, the test ended the process; refused directly with 740|
|chapters 6, 7, 8 and 9 again, with the tenth menu in the order of the menus|the test programs of chapters 6 to 9|as expected|

State 10.12.2026 ( chapter 10 again, package 0.7.4 ), same computer, without administrator rights, built from the commit that adds these lines into an empty folder; the DLL in the test folder compared by its hash. The checks of 0.7.3 above were run again; what changed:

|What it checks and why|How|Result|
|-|-|-|
|the focus moved to three elements inside the test program: one line per change, the second delivery counted but not shown, the result line names both numbers|test program|as expected: 3 changes, 6 events|
|the focus goes from the window of the test to a window of a second process ( the same test program started again ) and back to the same button: that must be two lines for the button, the other program counted, its button not named|the same, the second process ended and checked to be gone|as expected|
|copies with one protection taken out, in addition to the 20 above ( one of them now on the new counter of other programs ): the second delivery shown again, the element not remembered, another program not resetting the element, the words 'each arrives twice' for the wrong numbers|the tests above against each copy, and the unchanged source as a control|each of the 24 fails ( between 1 and 7 checks ); the control passes|
|the menu in the real demo: the menu bar is called 'Chapters', no finding about it; the focus recorded by the demo as changes, the numbers in the result line, no line twice in a row; from outside every event once|test program with UI automation|as expected, 42 elements, 6 findings; 3 changes from 6 events, from outside no parenthesis|
|chapters 6, 7, 8 and 9 again|the test programs of chapters 6 to 9|as expected|

State 10.12.2026 ( correction of chapter 10, package 0.7.5 ), same computer and way of building; what changed:

|What it checks and why|How|Result|
|-|-|-|
|the focus leaves the test window for a second process and comes back to *another* button ( empty, other program, OK ): that must be three lines, not four for the way back|test program; the same test against 0.7.4 as the version before|as expected: empty, empty, OK; 0.7.4 showed empty, empty, OK, empty, OK|
|copies with one protection taken out, the four about the old rule replaced by four about the new one: every element shown again, the time not remembered, a window of 5 s instead of 50 ms, the counter of other programs dropped|the tests above against each copy, and the unchanged source as a control|each of the 24 fails ( between 1 and 7 checks ); the control passes|
|the menu in the real demo and chapters 6 to 9 again|the test programs of chapters 6 to 10|as expected; in the demo 3 changes from 6 events|

State 10.12.2026 ( chapter 11, package 0.7.6 ), same computer, without administrator rights, built from commit `70d6bee` into an empty folder ( `0.7.6+70d6bee…` ); the DLL in all six test folders compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|the fields of an event: numbers without the culture of the computer ( the test runs in German ), line breaks and tabs taken out, a value cut after 80 characters ( exactly 80 kept ), no names or no values, lists of different length|test program|as expected|
|which events get a line: every own event, of the runtime only `ExceptionThrown` and `GCStart` and their versions; not `ExceptionThrownStop`, not `GCEnd`, not the same names from another source, not the own source written in small letters|the same|as expected|
|the words: line with seconds and '.NET runtime', the counted names ordered by number, then name, the sources, the result line in singular and plural, the limit of 300 lines ( reached and one more )|the same|as expected|
|a real recording inside the test program: two own events, an exception thrown and caught, a forced garbage collection; each must have its line, the exception with type and text, the collection with reason 1; the numbers of the result line must fit the lines; and the time the runtime events arrive|the same|as expected; the exception arrived 11 ms after the first own event, the second own event 1 ms after it|
|a recording of 0 s: the events of the runtime must still arrive ( they come through another thread, the class waits 1.5 s )|the same|as expected|
|a recording stopped after 0.5 s: back at once, what was recorded is kept|the same|as expected, back after about 2 s ( 1.5 s of them waiting )|
|the session names read from the output of `tracelog -l`, and the commands with the GUID of the demo, which must be the GUID .NET forms from the name of the source|the same|as expected|
|the explanation of `tracelog` against `logman query -ets`, a second program of Windows that lists the sessions: the same number and names; no administrator rights|the same|as expected, 1 session|
|copies with one protection taken out must fail: the own events not shown, collections not shown, the source of the runtime not checked, `ExceptionThrownStop` counted as an exception, `GCStart` without version not shown, `GCStartX` taken as a version, line breaks kept, values cut one too early, the culture of the computer, a value without a name, the runtime not named '.NET runtime', the limit of lines dropped or reached one too early, counted names not ordered by name, every `GC…` counted as a collection, the runtime not switched on, the exceptions not switched on, no waiting for the runtime, a stop losing the events, the own source only for critical events, session names not trimmed, empty names kept, the `#` before the GUID lost, administrator rights always said, 'events' for one event, lines indented like the counted names, one session too many|the tests above against each copy of the committed source, and the unchanged source as a control|each of the 27 fails ( between 1 and 10 checks ); the control passes|
|the menu in the real demo: version line, the eleven chapter menus in order, menu 11 with `Alt+E`; the recording ( during it all chapter menus usable, the item itself locked, afterwards free again ), the exception and garbage collection of the demo, the result line for 10 s; the explanation with the same sessions as `logman`; the demo ends when closed|test program with UI automation|as expected, 33 events in 10 s: 2 of the demo, 31 of the runtime|
|chapters 6 to 10 again, with the eleventh menu in the order of the menus|the test programs of chapters 6 to 10|as expected; chapter 10 now reads 44 elements in the demo|

State 11.12.2026 ( chapter 11 corrected after its review, package 0.8.0 ), same computer, without administrator rights, built from commit `0589351` into an empty folder ( `0.8.0+0589351…` ); the DLL in all six test folders compared by its hash. Only the changed checks are listed; all others of the table above ran again with the same result.

|What it checks and why|How|Result|
|-|-|-|
|a recording stopped after 0.5 s must not see its own stop: no line with `TaskCanceledException`, exactly the one exception of the test in the result line ( before: "2 exceptions" )|test program|as expected|
|a tool that ends with an exit code other than 0 gives no list but the code and the first line of its errors, else of its output, else "without a message"; `where.exe` with a name it cannot find ( exit 1 ) and, as the counter test, with one it finds ( exit 0, a list )|the same|as expected; `tracelog -l` itself ends with 0 here without rights ( measured before the change )|
|copies with one protection taken out: the five new ones are waiting with an exception again ( twice: without the option, and the old `try`/`catch` ), the exit code not checked, the output read before the errors, the reason without the message|the tests above against each copy of the committed source, and the unchanged source as a control|each of the 31 fails ( between 1 and 10 checks ); the control passes|
|the menu in the real demo and chapters 6 to 10 again|the test programs of chapters 6 to 11|as expected, 31 events in 10 s: 2 of the demo, 29 of the runtime, 1 exception|

State 11.12.2026 ( chapter 12, package 0.8.1 ), same computer ( Intel(R) Graphics ), without administrator rights, built from commit `9bba86d` into an empty folder ( `0.8.1+9bba86d…` ); the DLL in all seven test folders compared by its hash.

|What it checks and why|How|Result|
|-|-|-|
|the parts of a container built by hand: names and sizes, the checksum zero or set, not a container, cut short, a part pointing past the end, too many parts; the table of parts running past the end while every offset read is valid, 65 parts all in range, and 64 as the counter test|test program|as expected|
|the two ways on the CPU: 1,000,003 values ( not a multiple of 64, so the last group is not full ), the two roundings against one rounding computed by hand; they must differ in 299,673 values, as the probe measured before the chapter|the same|as expected|
|the comparison and its words with results built from the CPU: all rounded twice, all fused, one wrong value ( named with its index ), one value of the other way ( "mixed" ), values where the two ways never differ ( "tells nothing" ), lists of different length ( must throw )|the same|as expected|
|the real compilers: `fxc` writes DXBC with RDEF and SHEX, `dxc` DXIL; `precise` gives other bytes; the broken shader refused by both with "error" in the message, and an old result of the same name gone afterwards; a tool that is not there; a program that is no compiler ( `where.exe` ) gives nothing|the same|as expected; `dxc` ends with 0x80004005|
|the devices: Intel without `double`, WARP with, both feature level 12_1; an invalid driver type gives one line without a device|the same|as expected|
|the shader on both devices, 1,000,003 values each, compared bit by bit: WARP rounds twice, the graphics card fuses; with `precise` both round twice; DXIL and four bytes that are no shader both refused by Direct3D 11|the same|as expected|
|the three items as functions: four tools with a valid signature, three results and two refusals, the words for both devices|the same|as expected|
|copies with one protection taken out must fail: the check of the table of parts, the check of each part, the checksum, the sizes of the parts, the trimmed message, the old result deleted, the entry point, the ending `.dxil`, the words for a missing tool, the inputs, the way with two roundings, the counter of differences, the two counters of the ways, "neither", the check of the lengths, "tells nothing", "neither" in the words, the number of groups, the question for `double`, the feature levels asked, the level in words, `precise` run, "refused" and "FAILED" swapped, a failed compile taken for success, WARP twice instead of the graphics card, the number of values, the exit code in hex|the tests above against each copy of the committed source, and the unchanged source as a control|each of the 27 fails ( between 1 and 14 checks ); the control passes|
|the menu in the real demo: version line, the twelve chapter menus in order, menu 12 named '12: DirectX (fxc, dxc)' with `Alt+D`; the three items with their results; the demo ends when closed, and afterwards the window that was in front before the test is in front again|test program with UI automation|as expected|
|chapters 6 to 11 again, with the twelfth menu in the order of the menus|the test programs of chapters 6 to 11|as expected; chapter 10 now reads 46 elements in the demo, 6 findings ( none about menu 12 ); chapter 11 33 events in 10 s|

The first version of the test let one copy pass: without the check of the table, the case "too many parts" was still caught by the check of each part. The two cases with valid offsets were added; each of them alone catches that copy.

State 11.12.2026 ( chapter 12b, Direct3D 12, package 0.8.2 ), same computer ( Intel(R) Graphics, driver 32.0.101.7079 ), without administrator rights, built from commit `7c0670b` into an empty folder ( `0.8.2+7c0670b…` ); the DLL in all eight test folders compared by its hash. Only the new checks are listed; all checks of chapter 12 above ran again with the same result.

|What it checks and why|How|Result|
|-|-|-|
|the sizes of the six structures against the C headers ( 20, 56, 16, 56, 32, 16 ), and all 25 places in the tables against the count of the headers by `DECLSPEC_XFGVIRT`; as the counter test of that count, `ID3D11Device::CreateComputeShader` must come out as 18, the place measured in chapter 12|test program, reading the count written by a small tool from the headers of the Windows SDK|as expected|
|the source with its root signature and the root constant N; the lines that compute taken from a listing ( `mad`, `mul`, `add`, `fmul`, `fadd`, tertiary operations; not `ult`, `ld_structured`, `fsub` ); the root signature found in a container with `RTS0` and not in one with `RTS1`; the last line per device with results built from the CPU: `precise` holds in both, holds only in DXBC, neither, and values where the two ways never differ|the same|as expected|
|the five forms compiled: each with `RTS0` and a listing, and its first computing line `mad`, `mul [precise(x)]`, `fmul fast`, `fmul` ( twice ); without a listing asked for there is none; an unknown switch reaches `dxc` and is refused by name; the shader of chapter 12 has no root signature|the same|as expected|
|the adapters: the Intel graphics and WARP, the software adapter not counted twice; every form on both, 1,000,003 values each: WARP rounds twice in all five, the graphics card fuses in all but the DXBC with `precise`; four bytes that are no shader and the DXIL without root signature both refused by `CreateRootSignature`|the same|as expected|
|the new item as a function: five forms with their root signature, ten runs without a value that matches neither way, the graphics card before WARP, the two last lines|the same|as expected|
|copies of `D3D12Check` with one thing broken must fail: one place in a table, the size of one structure, the state after the barrier, the fence not waited for, the last line swapped, `fadd` missing in the listing, the software adapter not skipped, the number of groups, the root constant N, `precise` missing in the source, `-Gis` missing, the part `RTS0`, "tells nothing", WARP taken from the wrong end, the wrong form compared in the last line; and two new copies of `ShaderCheck`: the extra switch and the listing dropped|the tests above against each copy of the committed source, and the unchanged sources as controls|each of the 15 copies of `D3D12Check` fails ( between 1 and 13 checks ), each of the 29 of `ShaderCheck` as well; both controls pass|
|the menu in the real demo: the fourth item by its name, its result with five forms, ten runs and the two last lines; afterwards the window that was in front before is in front again|test program with UI automation|as expected, after a test error was fixed ( below )|
|chapters 6 to 11 again|the test programs of chapters 6 to 11|as expected; chapter 10 reads 46 elements, 6 findings; chapter 11 33 events in 10 s|

The first run of the click test failed by its own fault: it looked for the fourth item while menu 12 was closed after the third click, and UI automation does not see the items of a closed menu. The test now opens the menu first; the demo was not changed.

The copy with the state after the barrier left wrong ( unordered access instead of copy source ) was caught on this computer without the debug layer: closing the command list refused it ( `Close` failed with `E_INVALIDARG` ).

State 11.12.2026 ( chapter 12b reviewed, package 0.8.3 ), same computer, without administrator rights, built from commit `e65870b` into an empty folder ( `0.8.3+e65870b…` ); the source taken twice from the commit with `git archive`, both archives equal by SHA-256 and `HEAD` the same before and after, because the version number is given to the build by hand ( the folder of the archive has no `.git` ); the DLL in all eight test folders compared by its hash. Only the changed checks are listed.

|What it checks and why|How|Result|
|-|-|-|
|the last line read from the listings: as measured here ( `fast` without `precise`, not with `precise` or `-Gis` ), a missing listing and one without `fmul` ( "not seen" ), a form with `fast` on one line only ( "partly" ), fewer listings than forms; the real line of the menu item compared as a whole|test program|as expected|
|what the graphics card computes is no longer written in the test but in a table of expectations, one line per card ( here only Intel(R) Graphics ); a card that is not in the table is only shown. Counter tests: with a table without this card the cases of the graphics card are only shown ( 12 in the test program, 4 in the click test ) and nothing fails; with a wrong line for Intel ( DXBC with `precise` as fused ) exactly the two cases of that form fail; broken lines of the table are refused|the same, run with three tables|as expected|
|copies of `D3D12Check` with one thing broken, five new: the fixed last line of 0.8.2 back, "not seen" turned into "without", "partly" taken out, the listings not kept, `fadd` missing in the new search|the tests above against each copy of the committed source, and the unchanged source as a control|each of the 20 copies fails ( between 1 and 13 checks ), the control passes; the 29 copies of `ShaderCheck` fail as before|
|the menu in the real demo and chapters 6 to 11 again|the test programs of chapters 6 to 12|as expected|

The first run of the copies let one of the old ones not run at all: its text now stood twice in the source ( the new search uses the same pattern ), and the test refuses a copy whose text is not unique. That copy now uses a longer text; it fails again ( 2 checks ).

State 14.12.2026 ( chapter 12b reviewed again, package 0.9.0 ), same computer, without administrator rights, built from commit `0f1666c` into an empty folder ( `0.9.0+0f1666c…` ) in the same way as on 11.12.2026 ( two equal archives, `HEAD` the same before and after, the DLL in all test folders compared by its hash ). Only the changed checks are listed.

|What it checks and why|How|Result|
|-|-|-|
|the expectation for a graphics card holds only for the driver it was measured with: the table now carries the driver version, read from the registry ( the display class, `DriverDesc` equal to the name of the adapter ). The same card with another driver counts as not in the table, its cases are only shown; a line without the driver or with a broken version is refused|test program, run with four tables: the real one, one without this card, one for this card with another driver, one with a wrong line for Intel|the real table: as expected; without this card and with another driver: the 12 cases of the graphics card only shown, nothing fails ( click test: 4 ); the wrong line: exactly the two cases of that form fail|
|the last line names `contract` as well as `fast`: a listing with `contract` only, one with other flags only ( `reassoc`, `nnan`: "without" ), one with `fast` and `contract` mixed; the real line of the menu item compared as a whole|test program|as expected|
|copies of `D3D12Check` with one thing broken, two new: `contract` not counted, `contract` not named|the tests above against each copy of the committed source, and the unchanged source as a control|each of the 22 copies fails, the control passes; the 29 copies of `ShaderCheck` fail as before|
|the menu in the real demo and chapters 6 to 11 again|the test programs of chapters 6 to 12|as expected|

A first run of the click tests was stopped: they opened the demo in front while the computer was in use, and a menu closed under the test. The same build passed all click tests when nobody worked on the computer. The click tests still bring the demo to the front for their run; that is to be changed in its own round. **Update 14.12.26:** measured with a small probe window in six variants: a window that does not take the focus when it starts ( `ShowActivated` false ) stays behind, but opening a menu through UI automation ( `ExpandCollapsePattern.Expand` ) brings it to the front for about 0.9 s in every variant tried, also with `WS_EX_NOACTIVATE`. So a click test that opens menus cannot run fully in the background; it runs only when announced.

Not tested in chapter 12b: the case that the structures do not match the headers ( nothing can make them differ from outside, so the refusal itself never ran ), other graphics cards, the debug layer of Direct3D 12, `-Gfp` and shader models above 6.0, more than one computer; only the first graphics card is looked up in the table, and what the test does with a second one was never seen here ( this computer has one; **Update 14.12.26** ); a listing with `contract` from `dxc` itself ( the case is built by hand; **Update 14.12.26:** `dxc` 1.8.2502.11 compiled the shader of 12b in ten forms here, the default, `-Od`, `cs_6_6`, `cs_6_8`, `-HV 2021`, `-HV 202x`, 16-bit types, `-Gis`, `-fcgl` and `-Gis` with `#pragma clang fp contract( on )`: seven wrote `fast`, three no flag, none `contract` alone ).

Not tested in chapter 12: other graphics cards ( only Intel; whether a card from another maker fuses was not measured ), Direct3D 12 and running DXIL ( **Update 14.12.26:** both are measured in 12b ), other types than `float`, other shaders than compute shaders, a computer without the Windows SDK ( only a missing tool by name ), the times, more than one computer. **Update 14.12.26:** also not tested: closing the demo while item 3 or 4 computes ( the work goes on in a worker thread until the program ends ); a description of an adapter that fails in 12b ( the adapter is released then since 'D3D12Check' 0.2.1, checked only in the code, such a failure could not be produced ).

Not tested in chapter 11: an ETW session with administrator rights ( the commands shown were not run ), `traceview`, other keywords or levels of the runtime, events of other programs, a recording with more than 300 lines in the real demo ( only in the words ), a computer without the Windows SDK, more than one computer.

Not tested in chapter 10: the trees of other programs ( only the own window ), the raw view and the content view of UI automation ( only the control view ), other events than the focus, a real screen reader, the work inside `inspect` and `accevent` ( `inspect` only started ), the demo when Windows scales the screen differently, more than one computer.

Not tested in chapter 9: changing or embedding a manifest through the demo ( it only reads ), which settings of a manifest Windows really takes ( only whether it accepts it ), 32-bit and ARM64 files, very large manifests ( the largest here: 1,898 bytes ), a manifest with a name instead of a number in a real file ( only without a file ), a file that changes while it is read, more than one computer.

Not tested in chapter 8: installing a package ( nothing was installed ), whether a signature fits the content ( only read ), bundles ( only refused ), other hash methods than SHA-256, packages for ARM64 or x86, a package written by Visual Studio, packages of the Store, very large packages ( the largest here: 505 blocks ), `makepri` with languages ( only scale ), more than one computer.

Not tested in chapter 7: stops other than `0x300` and other layers stopping, a 32-bit program, `-logtoxml` without administrator rights, a `GlobalFlag` stored as a number, a computer without the Windows SDK, the demo under `cdb` with the verifier ( only without a debugger ), more than one computer.

Not tested in chapter 6: a report written by the kit on an English Windows ( **Update 09.12.26:** its names now come from the language file of the kit, table above; the messages of such a report were not seen ), other versions of the kit, a report of the kit for a packaged app ( MSIX ) ( **Update 09.12.26:** measured with one package, above; not tested: bundles, ARM64, a package with more than one app ).

Not tested: closing the program while Hello asks, a refused finger up to the end, the PIN instead of the finger, a computer without Hello. Chapter 3: 3b without the internet, a computer without the Windows SDK, another computer. **Update 08.12.26 ( R11 ):** revoked and expired ( also with a time stamp ) are now tested with 3d; not tested: the program killed while the CA is trusted, other Authenticode settings ( the cause above is an assumption ), a 32-bit process; Windows shut down while 3d runs. **Update 08.12.26 ( R12 ):** also not tested: logging off while 3d runs; in both cases the window probably cannot wait for the removal, so the CA would stay until the next start of 3d ( assumption ). Not tested either: closing the window while the question of Windows to trust the CA is still open ( measured: that question does not lock the window of the demo ); removing the CA left after 'No' through the menu ( 3d or Delete; only the code they call was tested, R11b ); a version that removes the CA despite 'No', to show that the test would notice. Chapter 4: a computer without the debugging tools, a dump while Windows Hello asks, very little free disk space, other processor types ( only x64 ). **Update 08.12.26 ( R12b ):** since 'TestAuthority' 0.1.2 the demo checks nothing after 'Yes' when it was closed while the question of Windows was open, and removes the trust at once; this is not yet tested with the finger. Chapter 4 not tested: the symbol server item clicked in the real demo ( only through the test program ), the symbol server without the internet or behind a proxy, a computer with WinDbg but without the Windows SDK, the package of WinDbg for another user only. **Update 08.12.26 ( R12c ):** the symbol server item is now tested in the real demo ( table above ). Also not tested: a slow connection, where the time limit of 5 minutes ( measured 86 to 162 s here with an empty cache ) stops `cdb` during a download, and what such a stop leaves in the cache; a symbol file placed into the cache by another program. **Update 09.12.26 ( R12d ):** a stop during a download is now tested with a limit of 20 s ( table above ); it left 4 files, more than the 2 found ( probably a file that was not finished, not checked ), and the next look was not tested on such a cache. Not tested: a stopped `cdb` whose output cannot be read ( only a report built by the test ), whether `cdb` asks twice for one file, deleting the cache through the menu while it cannot be counted ( only through the test program ). **Update 09.12.26 ( D5 ):** chapter 3 is now tested with the finger in three of the cases above ( table above ): closing the window while the question of Windows to trust the CA is open, removing the CA left after 'No' through Delete, and the 'No' case against 'Yes'. Still not tested: removing that CA by the next start of 3d through the menu ( only the code it calls, R11b ); closing while the question is open has no counter test ( there is no version without the case ). **Update 09.12.26 ( R12e ):** the failed reading is tested only on prepared readings, not with a real `cdb` ( it could not be produced ); the shorter time of 'cdb ran' only in the code ( the difference is too small to measure next to 20 s; a stop measured 20.1 s before and after ); 'Delete the symbol cache' on a cache that cannot be counted but can be deleted could not be produced ( with the access to a folder denied, deleting fails as well, measured ) and is checked only in the code, as is a cache that becomes uncountable while it is deleted. **Update 09.12.26 ( R12f ):** that `cdb` is still running after a stop and its process id is named is checked only in the code ( a `cdb` that survives the stop could not be produced; after a real stop at 20 s it was gone ).

Not tested in chapter 5: a computer without the Windows Performance Toolkit or with another version of it ( the counts 2, 2 and 42 hold for 11.7.395 ); closing the window while Windows asks for `WprHelper` or while it records; a `WprHelper` killed during the recording ( then the recording of `wpr` would keep running until `wpr -cancel`, assumption ); a process of another user at the pipe ( only the check of the process id in the code ); ~~a signed `WprHelper`~~ ( **Update 09.12.26 ( R14 ):** tested, table below ); swapping `WprHelper.exe` between the check and the start; whether the group 'Performance Log Users' would really spare the administrator rights.

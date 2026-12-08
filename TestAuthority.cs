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
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace WindowsHelloDemo
{
    /// <summary>
    /// Options of chapter 3d.
    /// TimestampServer: for the copy that expires with a time stamp, null = that case is left out.
    /// ShortLife: how long the two short certificates are valid ( signed at once, checked after they expired ).
    /// ThumbprintKnown: called with the SHA-1 thumbprint of the CA before Windows is asked to trust it ( a test can recognize
    /// the dialog of Windows by it ).
    /// RevocationUrlKnown: called with the address of the revocation list before any copy is checked ( a test can disturb
    /// the service there, e.g. with a broken connection ).
    /// </summary>
    public sealed record TrustOptions( string? TimestampServer, TimeSpan ShortLife, Action<string>? ThumbprintKnown = null,
        Action<string>? RevocationUrlKnown = null );

    /// <summary>
    /// One signed copy of chapter 3d: what it shows, what was expected, what the check found.
    /// </summary>
    /// ExpectedDetail: text that must appear in what Windows reports for the certificate ( RevocationDetail ), or null.
    public sealed record TrustCase( string Name, string File, SignatureState Expected, int ExpectedCode, string? ExpectedDetail, SignatureResult? Result )
    {
        /// <summary>true if the check found the expected state, code and detail</summary>
        public bool AsExpected => Result != null && Result.State == Expected && Result.Code == ExpectedCode
            && ( ExpectedDetail == null || Result.RevocationDetail?.Contains( ExpectedDetail, StringComparison.Ordinal ) == true );
    }   // end: TrustCase

    /// <summary>
    /// What chapter 3d found. Before / After: the good copy checked before the CA was trusted and after it was removed
    /// ( both must say "not trusted" ). Left: certificates of a test CA still in CurrentUser\Root at the end.
    /// ServiceBroken: connections to the revocation list that broke before a whole request came ( the service goes on ).
    /// </summary>
    public sealed record TrustReport( string? Thumbprint, bool Trusted, bool Removed, int Left, SignatureResult? Before,
        SignatureResult? After, IReadOnlyList<TrustCase> Cases, int ServiceRequests, IReadOnlyList<string> Log, string Text,
        int ServiceBroken = 0 );

    /// <summary>
    /// Chapter 3d: a test CA that Windows trusts for a moment, with a log of adding and removing it.
    /// The CA lives only in memory: RSA 2048, valid for one hour, only for code signing ( extended key usage ), no CA below it.
    /// Its private key is never stored: if the CA stays trusted after a crash, nobody can issue certificates with it, and an
    /// hour later it has expired. Into CurrentUser\Root goes only the public certificate; Windows asks the user itself
    /// ( "Sicherheitswarnung", measured 08.12.26, also when it is removed ), no administrator rights.
    /// The CA issues certificates for six copies of a program: good, revoked ( in its revocation list ), revocation address
    /// without an answer, no revocation address, short-lived without and with a time stamp. The revocation list is served by a
    /// small service on 127.0.0.1 ( measured 08.12.26: a file:// address is not fetched, Windows says "offline" ). Every run
    /// has its own CA and address, so nothing comes from the cache of Windows of an earlier run; within a run Windows takes the
    /// list of the same issuer it already has ( see below, the order of the checks ). A connection that breaks does not stop
    /// the service ( review 08.12.26 ).
    /// Measured 08.12.26: before the trust and after its removal Windows cannot build the chain at all ( "incomplete",
    /// the CA exists nowhere else ). "Offline" and "no address" stay "valid" for WinVerifyTrust: the Authenticode settings of
    /// this computer ( Software Publishing State 0x23C00 ) let an unknown revocation status pass; the report per certificate
    /// ( 3b ) shows them ( assumed: the flags "offline ok" in that value; not checked by changing it ). Windows takes a
    /// revocation list of the same issuer it already has, so those two are checked first.
    /// The trust is removed in every case in which Run comes to its end; the program must not end before ( MainWindow waits when
    /// it is closed ). Killed from outside, the CA stays trusted until the next run or "Delete" ( one hour at most, no key ).
    /// Since 0.1.2: stopped ( program closed ) while Windows still asks to add the CA, Run checks nothing after a "Yes" and removes
    /// the trust at once ( the question of Windows is not modal to the program, measured 08.12.26 ).
    /// Log: TrustLogFile, only appended, one line per adding, removing, check of the removal and left-over removed.
    /// Order of Run: remove left-overs, CA and certificates, sign the copies, check the good copy ( not trusted ), trust, check
    /// all copies, wait until the short ones expired and check them, remove the trust ( also on error ), check the removal and
    /// the good copy again ( not trusted ), remove certificates, keys and copies.
    /// Nothing goes to the internet, except the time stamp ( TimestampServer, as chapter 3e ).
    /// No user interface, no message boxes; the dialogs of Windows come from Windows.
    /// created on: 08.12.26
    /// last edit: 08.12.26
    /// </summary>
    public static class TestAuthority
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1.2";

        /// <summary>start of the subject of every test CA</summary>
        public const string CaSubject = "CN=Windows-Hello-Demo test CA";

        /// <summary>start of the subject of every certificate the test CA issues</summary>
        public const string LeafSubject = "CN=Windows-Hello-Demo test leaf";

        /// <summary>log of adding and removing, only appended</summary>
        public static string TrustLogFile => Path.Combine( Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData ), "Windows-Hello-Demo", "trust-log.txt" );

        const string codeSigning = "1.3.6.1.5.5.7.3.3";
        const int CERT_E_EXPIRED = unchecked( ( int ) 0x800B0101 );
        const int CERT_E_REVOKED = unchecked( ( int ) 0x800B010C );
        const int CRYPT_E_NO_REVOCATION_CHECK = unchecked( ( int ) 0x80092012 );
        const int CRYPT_E_REVOCATION_OFFLINE = unchecked( ( int ) 0x80092013 );

        static readonly object logLock = new object( );

        /// <summary>
        /// Test CAs and their certificates that are still in the stores of the current user ( e.g. after a crash ). Only reads.
        /// </summary>
        public static ( int roots, int leaves ) Leftovers( )
        {
            using X509Store root = new X509Store( StoreName.Root, StoreLocation.CurrentUser );
            root.Open( OpenFlags.ReadOnly );
            using X509Store my = new X509Store( StoreName.My, StoreLocation.CurrentUser );
            my.Open( OpenFlags.ReadOnly );
            return ( root.Certificates.Count( c => c.Subject.StartsWith( CaSubject, StringComparison.Ordinal ) ),
                my.Certificates.Count( c => c.Subject.StartsWith( LeafSubject, StringComparison.Ordinal ) ) );

        }   // end: ( int, int ) Leftovers

        /// <summary>
        /// Removes left-over test CAs from CurrentUser\Root ( Windows asks for each ) and left-over certificates with their keys
        /// from CurrentUser\My; every removal goes into the log. Never throws.
        /// </summary>
        public static ( int removed, string note ) RemoveLeftovers( List<string>? log = null )
        {
            int removed = 0;
            List<string> notes = new List<string>( );
            try
            {
                using X509Store root = new X509Store( StoreName.Root, StoreLocation.CurrentUser );
                root.Open( OpenFlags.ReadWrite );
                foreach ( X509Certificate2 ca in root.Certificates.Where( c => c.Subject.StartsWith( CaSubject, StringComparison.Ordinal ) ).ToList( ) )
                {   // Windows asks
                    try
                    {
                        root.Remove( ca );
                        removed++;
                        Log( log, "left over, removed", ca );
                    }
                    catch ( CryptographicException error )
                    {   // refused or failed: it stays
                        notes.Add( $"stays in CurrentUser\\Root: {ca.Thumbprint} ( {error.Message} )" );
                        Log( log, "left over, NOT removed: " + error.Message, ca );
                    }   // end: refused or failed: it stays
                }   // end: Windows asks
                removed += RemoveLeaves( notes );
            }
            catch ( Exception error )
            {   // say it
                notes.Add( "error: " + error.Message );
            }   // end: say it
            return ( removed, notes.Count == 0 ? "ok" : string.Join( "; ", notes ) );

        }   // end: ( int, string ) RemoveLeftovers

        /// <summary>
        /// Chapter 3d, see the head of the class. Never throws; the trust is removed in every case.
        /// </summary>
        /// <param name="source">program to copy, e.g. this program</param>
        /// <param name="options">time stamp server, life of the short certificates, notice of the thumbprint</param>
        /// <param name="progress">a line per step, for the display; may be null</param>
        /// <param name="token">ends the waiting for the short certificates; the trust is removed all the same</param>
        public static TrustReport Run( string source, TrustOptions options, Action<string>? progress, CancellationToken token )
        {
            List<string> log = new List<string>( );
            List<TrustCase> cases = new List<TrustCase>( );
            List<string> notes = new List<string>( );
            string? thumbprint = null;
            bool trusted = false;
            bool removed = false;
            int left = -1;
            SignatureResult? before = null;
            SignatureResult? after = null;
            CrlService? service = null;
            X509Certificate2? ca = null;
            X509Certificate2? caPublic = null;
            List<string> copies = new List<string>( );
            bool createdFolder = false;
            try
            {
                ( int leftRoots, int leftLeaves ) = Leftovers( );
                if ( leftRoots + leftLeaves > 0 )
                {   // from an earlier run
                    progress?.Invoke( $"Left over from an earlier run: {leftRoots} test CA, {leftLeaves} certificates; removing them ( Windows asks ) ..." );
                    ( int count, string note ) = RemoveLeftovers( log );
                    progress?.Invoke( $"Removed: {count} ( {note} )." );
                }   // end: from an earlier run

                string run = Guid.NewGuid( ).ToString( "N" ).Substring( 0, 12 );
                DateTimeOffset now = DateTimeOffset.UtcNow;
                using RSA caKey = RSA.Create( 2048 );
                CertificateRequest caRequest = new CertificateRequest( $"{CaSubject} {run}", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1 );
                caRequest.CertificateExtensions.Add( new X509BasicConstraintsExtension( true, true, 0, true ) );
                caRequest.CertificateExtensions.Add( new X509KeyUsageExtension( X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true ) );
                caRequest.CertificateExtensions.Add( new X509EnhancedKeyUsageExtension( new OidCollection { new Oid( codeSigning ) }, false ) );
                caRequest.CertificateExtensions.Add( new X509SubjectKeyIdentifierExtension( caRequest.PublicKey, false ) );
                ca = caRequest.CreateSelfSigned( now.AddMinutes( -5 ), now.AddHours( 1 ) );
                caPublic = X509CertificateLoader.LoadCertificate( ca.RawData );
                thumbprint = caPublic.Thumbprint;
                progress?.Invoke( $"Test CA '{caPublic.GetNameInfo( X509NameType.SimpleName, false )}' in memory, valid until {caPublic.NotAfter:HH:mm}, only for code signing, thumbprint {thumbprint}; its private key is never stored." );

                service = new CrlService( ca );
                string goodUrl = service.Url( run );
                string deadUrl = $"http://127.0.0.1:{CrlService.FreePort( )}/{run}.crl";
                options.RevocationUrlKnown?.Invoke( goodUrl );

                DateTimeOffset shortEnd = now + options.ShortLife;
                // offline and no-address first: Windows takes a revocation list of the same issuer that it already has, also for
                // a certificate whose own address does not answer ( measured 08.12.26: "checked, not revoked" after "good" ).
                // Both stay "valid" for WinVerifyTrust ( Software Publishing State 0x23C00: offline ok ), only the report per
                // certificate shows the code.
                ( string name, string? url, bool revoked, DateTimeOffset end, string? stamp, SignatureState state, int code, string? detail, bool online )[ ] plan =
                {   // the six copies: name, revocation address, revoked, end of validity, time stamp, expected
                    ( "offline", deadUrl, false, now.AddMinutes( 50 ), null, SignatureState.Valid, 0, $"result 0x{CRYPT_E_REVOCATION_OFFLINE:X8}", true ),
                    ( "no-address", null, false, now.AddMinutes( 50 ), null, SignatureState.Valid, 0, $"result 0x{CRYPT_E_NO_REVOCATION_CHECK:X8}", true ),
                    ( "good", goodUrl, false, now.AddMinutes( 50 ), null, SignatureState.Valid, 0, "checked, not revoked", true ),
                    ( "revoked", goodUrl, true, now.AddMinutes( 50 ), null, SignatureState.Revoked, CERT_E_REVOKED, null, true ),
                    ( "expired", goodUrl, false, shortEnd, null, SignatureState.Expired, CERT_E_EXPIRED, null, false ),
                    ( "expired-stamped", goodUrl, false, shortEnd, options.TimestampServer, SignatureState.Valid, 0, null, false )
                };   // end: the six copies
                createdFolder = !Directory.Exists( TestSigning.CopyFolder );
                Directory.CreateDirectory( TestSigning.CopyFolder );
                List<( int index, string file )> signed = new List<( int, string )>( );
                for ( int i = 0; i < plan.Length; i++ )
                {   // certificate, copy, signature
                    if ( plan[ i ].name == "expired-stamped" && plan[ i ].stamp == null )
                        continue;
                    using X509Certificate2 leaf = Issue( ca, $"{LeafSubject} {plan[ i ].name} {run}", plan[ i ].url, now.AddMinutes( -5 ), plan[ i ].end );
                    if ( plan[ i ].revoked )
                        service.Revoke( leaf );
                    string copy = Path.Combine( TestSigning.CopyFolder, Path.GetFileNameWithoutExtension( source ) + "-ca-" + plan[ i ].name + Path.GetExtension( source ) );
                    File.Copy( source, copy, true );
                    copies.Add( copy );
                    ( bool ok, string text ) = TestSigning.RunSign( copy, leaf.Thumbprint, plan[ i ].stamp );
                    if ( ok )
                        signed.Add( ( i, copy ) );
                    else
                        notes.Add( $"{plan[ i ].name} not signed: {text}" );
                }   // end: certificate, copy, signature
                progress?.Invoke( $"{signed.Count} copies signed by the test CA ( revocation list at {goodUrl} ){( options.TimestampServer == null ? "" : ", one with a time stamp of " + options.TimestampServer )}." );

                string? goodCopy = signed.Where( s => plan[ s.index ].name == "good" ).Select( s => s.file ).FirstOrDefault( );
                if ( goodCopy != null )
                {   // counter-check: before the trust
                    before = SignatureCheck.Check( goodCopy, true );
                    progress?.Invoke( "Before the trust: " + SignatureCheck.Describe( goodCopy, before ) );
                }   // end: counter-check: before the trust

                options.ThumbprintKnown?.Invoke( thumbprint );
                progress?.Invoke( "Asking Windows to trust the test CA ( CurrentUser\\Root ): Windows shows its own question ..." );
                trusted = Trust( caPublic, log, notes );
                progress?.Invoke( trusted ? "Trusted: the test CA is in CurrentUser\\Root ( logged )." : "NOT trusted: " + string.Join( "; ", notes ) );
                if ( trusted && token.IsCancellationRequested )
                {   // closed while Windows asked: no checks, remove the trust at once ( finally below )
                    notes.Add( "stopped while Windows asked, no checks" );
                    progress?.Invoke( "Stopped while Windows asked: no checks, the trust is removed now." );
                }   // end: closed while Windows asked
                else if ( trusted )
                {   // the copies with revocation, then the short ones after they expired
                    foreach ( ( int index, string file ) in signed.Where( s => plan[ s.index ].online ) )
                    {
                        SignatureResult result = SignatureCheck.Check( file, true );
                        cases.Add( new TrustCase( plan[ index ].name, file, plan[ index ].state, plan[ index ].code, plan[ index ].detail, result ) );
                        progress?.Invoke( $"{plan[ index ].name}: " + SignatureCheck.Describe( file, result ) );
                    }
                    TimeSpan wait = shortEnd - DateTimeOffset.UtcNow + TimeSpan.FromSeconds( 5 );
                    if ( wait > TimeSpan.Zero )
                    {   // the short certificates must have expired
                        progress?.Invoke( $"Waiting {wait.TotalSeconds:0} s until the short certificates have expired ( {shortEnd.ToLocalTime( ):HH:mm:ss} ) ..." );
                        token.WaitHandle.WaitOne( wait );
                    }   // end: the short certificates must have expired
                    if ( token.IsCancellationRequested )
                        notes.Add( "stopped before the short certificates expired" );
                    else
                        foreach ( ( int index, string file ) in signed.Where( s => !plan[ s.index ].online ) )
                        {
                            SignatureResult result = SignatureCheck.Check( file );
                            cases.Add( new TrustCase( plan[ index ].name, file, plan[ index ].state, plan[ index ].code, plan[ index ].detail, result ) );
                            progress?.Invoke( $"{plan[ index ].name}: " + SignatureCheck.Describe( file, result ) );
                        }
                }   // end: the copies with revocation, then the short ones after they expired
            }
            catch ( Exception error )
            {   // the demo goes on, the trust is removed below
                notes.Add( "error: " + error.Message );
            }   // end: the demo goes on, the trust is removed below
            finally
            {
                if ( trusted && caPublic != null )
                {   // remove the trust in every case
                    progress?.Invoke( "Removing the trust: Windows asks again ..." );
                    removed = Untrust( caPublic, log, notes );
                }   // end: remove the trust in every case
                try
                {
                    left = Leftovers( ).roots;
                    if ( caPublic != null )
                        Log( log, $"removal checked: {left} test CA left in CurrentUser\\Root", caPublic );
                    string? goodCopy = copies.FirstOrDefault( c => c.EndsWith( "-ca-good" + Path.GetExtension( source ), StringComparison.OrdinalIgnoreCase ) );
                    if ( goodCopy != null && File.Exists( goodCopy ) )
                    {   // counter-check: after the removal
                        after = SignatureCheck.Check( goodCopy, true );
                        progress?.Invoke( "After the removal: " + SignatureCheck.Describe( goodCopy, after ) );
                    }   // end: counter-check: after the removal
                    RemoveLeaves( notes );
                    foreach ( string copy in copies )
                        File.Delete( copy );
                    if ( createdFolder && Directory.Exists( TestSigning.CopyFolder ) && !Directory.EnumerateFileSystemEntries( TestSigning.CopyFolder ).Any( ) )
                        Directory.Delete( TestSigning.CopyFolder );   // the folder only if this run made it and it is empty
                }
                catch ( Exception error )
                {   // say it
                    notes.Add( "cleaning up: " + error.Message );
                }   // end: say it
                service?.Dispose( );
                ca?.Dispose( );
                caPublic?.Dispose( );
            }
            return ( new TrustReport( thumbprint, trusted, removed, left, before, after, cases, service?.Requests ?? 0, log,
                notes.Count == 0 ? "ok" : string.Join( "; ", notes ), service?.Broken ?? 0 ) );

        }   // end: TrustReport Run

        /// <summary>
        /// The report as lines for the display.
        /// </summary>
        public static IEnumerable<string> Describe( TrustReport report )
        {
            foreach ( TrustCase c in report.Cases )
                yield return ( $"{c.Name}: {( c.AsExpected ? "as expected" : "NOT as expected" )} ( {c.Result?.State}, 0x{c.Result?.Code ?? 0:X8}; expected {c.Expected}, 0x{c.ExpectedCode:X8}{( c.ExpectedDetail == null ? "" : ", Windows reports '" + c.ExpectedDetail + "'" )} )." );
            yield return ( $"Before the trust: {report.Before?.State}; after the removal: {report.After?.State}; test CA left in CurrentUser\\Root: {report.Left}; requests for the revocation list: {report.ServiceRequests}{( report.ServiceBroken > 0 ? $", broken connections: {report.ServiceBroken}" : "" )}." );
            yield return ( $"Log: {TrustLogFile}" );
            foreach ( string line in report.Log )
                yield return ( "   " + line );
            if ( report.Text != "ok" )
                yield return ( report.Text + "." );

        }   // end: IEnumerable<string> Describe

        /// <summary>
        /// certificate for code signing issued by the CA, stored with its key in CurrentUser\My ( signtool takes it from there )
        /// </summary>
        static X509Certificate2 Issue( X509Certificate2 ca, string subject, string? revocationUrl, DateTimeOffset start, DateTimeOffset end )
        {
            using RSA key = RSA.Create( 2048 );
            CertificateRequest request = new CertificateRequest( subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1 );
            request.CertificateExtensions.Add( new X509BasicConstraintsExtension( false, false, 0, true ) );
            request.CertificateExtensions.Add( new X509KeyUsageExtension( X509KeyUsageFlags.DigitalSignature, true ) );
            request.CertificateExtensions.Add( new X509EnhancedKeyUsageExtension( new OidCollection { new Oid( codeSigning ) }, false ) );
            request.CertificateExtensions.Add( X509AuthorityKeyIdentifierExtension.CreateFromCertificate( ca, true, false ) );
            if ( revocationUrl != null )
                request.CertificateExtensions.Add( CertificateRevocationListBuilder.BuildCrlDistributionPointExtension( new[ ] { revocationUrl } ) );
            byte[ ] serial = RandomNumberGenerator.GetBytes( 16 );
            serial[ 0 ] &= 0x7F;
            using X509Certificate2 issued = request.Create( ca, start, end, serial );
            using X509Certificate2 withKey = issued.CopyWithPrivateKey( key );

            // as TestSigning.Create: through a PFX in memory into a stored key that cannot be exported
            byte[ ] pfx = withKey.Export( X509ContentType.Pfx );
            try
            {
                X509Certificate2 stored = X509CertificateLoader.LoadPkcs12( pfx, null,
                    X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet );
                using X509Store store = new X509Store( StoreName.My, StoreLocation.CurrentUser );
                store.Open( OpenFlags.ReadWrite );
                store.Add( stored );
                return ( stored );
            }
            finally
            {
                CryptographicOperations.ZeroMemory( pfx );
            }

        }   // end: X509Certificate2 Issue

        /// <summary>
        /// the CA ( public certificate only ) into CurrentUser\Root; Windows asks, "no" comes back as an exception
        /// </summary>
        static bool Trust( X509Certificate2 caPublic, List<string> log, List<string> notes )
        {
            try
            {
                using X509Store root = new X509Store( StoreName.Root, StoreLocation.CurrentUser );
                root.Open( OpenFlags.ReadWrite );
                root.Add( caPublic );
                bool found = root.Certificates.Find( X509FindType.FindByThumbprint, caPublic.Thumbprint, false ).Count > 0;
                Log( log, found ? "added" : "added, but NOT found", caPublic );
                return ( found );
            }
            catch ( CryptographicException error )
            {   // e.g. the user said no
                notes.Add( "Windows did not add it: " + error.Message );
                Log( log, "NOT added: " + error.Message, caPublic );
                return ( false );
            }   // end: e.g. the user said no

        }   // end: bool Trust

        /// <summary>
        /// removes the CA from CurrentUser\Root; Windows asks; true if it is gone
        /// </summary>
        static bool Untrust( X509Certificate2 caPublic, List<string> log, List<string> notes )
        {
            try
            {
                using X509Store root = new X509Store( StoreName.Root, StoreLocation.CurrentUser );
                root.Open( OpenFlags.ReadWrite );
                root.Remove( caPublic );
                using X509Store fresh = new X509Store( StoreName.Root, StoreLocation.CurrentUser );
                fresh.Open( OpenFlags.ReadOnly );
                bool gone = fresh.Certificates.Find( X509FindType.FindByThumbprint, caPublic.Thumbprint, false ).Count == 0;
                Log( log, gone ? "removed" : "removal answered, but still there", caPublic );
                if ( !gone )
                    notes.Add( "the test CA is still in CurrentUser\\Root" );
                return ( gone );
            }
            catch ( CryptographicException error )
            {   // e.g. the user said no: it stays, valid for less than an hour, without a key
                notes.Add( "Windows did not remove it: " + error.Message );
                Log( log, "NOT removed: " + error.Message, caPublic );
                return ( false );
            }   // end: e.g. the user said no: it stays, valid for less than an hour, without a key

        }   // end: bool Untrust

        /// <summary>
        /// removes the certificates of test CAs and their keys from CurrentUser\My
        /// </summary>
        static int RemoveLeaves( List<string> notes )
        {
            int removed = 0;
            using X509Store my = new X509Store( StoreName.My, StoreLocation.CurrentUser );
            my.Open( OpenFlags.ReadWrite );
            foreach ( X509Certificate2 leaf in my.Certificates.Where( c => c.Subject.StartsWith( LeafSubject, StringComparison.Ordinal ) ).ToList( ) )
            {   // certificate and key
                using RSA? key = leaf.GetRSAPrivateKey( );
                my.Remove( leaf );
                removed++;
                if ( key is RSACng cng )
                    cng.Key.Delete( );
                else if ( key is RSACryptoServiceProvider csp )
                {
                    csp.PersistKeyInCsp = false;
                    csp.Clear( );
                }
                else if ( key != null )
                    notes.Add( "key of an unknown kind not deleted: " + key.GetType( ).Name );
                leaf.Dispose( );
            }   // end: certificate and key
            return ( removed );

        }   // end: int RemoveLeaves

        /// <summary>
        /// one line into the log file and the list: time, action, store, thumbprint, subject, end of validity
        /// </summary>
        static void Log( List<string>? log, string action, X509Certificate2 ca )
        {
            string line = $"{DateTime.Now:dd.MM.yy HH:mm:ss} | {action} | CurrentUser\\Root | {ca.Thumbprint} | {ca.Subject} | valid until {ca.NotAfter:dd.MM.yy HH:mm}";
            log?.Add( line );
            try
            {
                lock ( logLock )
                {
                    Directory.CreateDirectory( Path.GetDirectoryName( TrustLogFile )! );
                    File.AppendAllText( TrustLogFile, line + Environment.NewLine, new UTF8Encoding( false ) );
                }
            }
            catch ( Exception error ) when ( error is IOException || error is UnauthorizedAccessException )
            {   // the line stays in the list of the report
                log?.Add( "   ( not written to the log file: " + error.Message + " )" );
            }   // end: the line stays in the list of the report

        }   // end: void Log

        /// <summary>
        /// serves the revocation list of the CA on 127.0.0.1 ( one answer per connection, HTTP/1.1 ), counts the requests
        /// </summary>
        sealed class CrlService : IDisposable
        {
            readonly X509Certificate2 ca;
            readonly TcpListener listener;
            readonly List<( byte[ ] serial, DateTimeOffset time )> revoked = new List<( byte[ ], DateTimeOffset )>( );
            volatile byte[ ] crl;
            int number = 1;
            int requests;
            int broken;

            /// <summary>requests so far</summary>
            public int Requests => Volatile.Read( ref requests );

            /// <summary>connections that broke or closed before a whole request came, so far</summary>
            public int Broken => Volatile.Read( ref broken );

            public CrlService( X509Certificate2 ca )
            {
                this.ca = ca;
                crl = Build( );
                listener = new TcpListener( IPAddress.Loopback, 0 );
                listener.Start( );
                new Thread( Serve ) { IsBackground = true, Name = "revocation list" }.Start( );

            }   // end: CrlService

            /// <summary>address of the list for this run</summary>
            public string Url( string run ) => $"http://127.0.0.1:{( ( IPEndPoint ) listener.LocalEndpoint ).Port}/{run}.crl";

            /// <summary>puts the certificate into the list</summary>
            public void Revoke( X509Certificate2 leaf )
            {
                lock ( revoked )
                {
                    revoked.Add( ( leaf.SerialNumberBytes.ToArray( ), DateTimeOffset.UtcNow.AddMinutes( -1 ) ) );
                    number++;
                    crl = Build( );
                }

            }   // end: void Revoke

            byte[ ] Build( )
            {
                CertificateRevocationListBuilder builder = new CertificateRevocationListBuilder( );
                foreach ( ( byte[ ] serial, DateTimeOffset time ) in revoked )
                    builder.AddEntry( serial, time, X509RevocationReason.KeyCompromise );
                DateTimeOffset now = DateTimeOffset.UtcNow;
                return ( builder.Build( ca, number, now.AddMinutes( 30 ), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1, now.AddMinutes( -2 ) ) );

            }   // end: byte[] Build

            void Serve( )
            {
                try
                {
                    while ( true )
                    {   // one answer per connection
                        using TcpClient client = listener.AcceptTcpClient( );
                        try
                        {
                            using NetworkStream stream = client.GetStream( );
                            stream.ReadTimeout = 5000;
                            stream.WriteTimeout = 5000;
                            byte[ ] buffer = new byte[ 4096 ];
                            int total = 0;
                            int read;
                            bool complete = false;
                            while ( total < buffer.Length && ( read = stream.Read( buffer, total, buffer.Length - total ) ) > 0 )
                            {   // the request ends with an empty line
                                total += read;
                                if ( Encoding.ASCII.GetString( buffer, 0, total ).Contains( "\r\n\r\n", StringComparison.Ordinal ) )
                                {
                                    complete = true;
                                    break;
                                }
                            }   // end: the request ends with an empty line
                            if ( !complete )
                            {   // closed or broken before the request was complete: no answer, the next connection counts
                                Interlocked.Increment( ref broken );
                                continue;
                            }   // end: closed or broken before the request was complete
                            Interlocked.Increment( ref requests );
                            byte[ ] body = crl;
                            byte[ ] head = Encoding.ASCII.GetBytes( $"HTTP/1.1 200 OK\r\nContent-Type: application/pkix-crl\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n" );
                            stream.Write( head, 0, head.Length );
                            stream.Write( body, 0, body.Length );
                        }
                        catch ( IOException )
                        {   // one connection broke ( reset, time limit ): the service goes on ( review Q3, 08.12.26 )
                            Interlocked.Increment( ref broken );
                        }   // end: one connection broke
                    }   // end: one answer per connection
                }
                catch ( Exception error ) when ( error is SocketException || error is IOException || error is ObjectDisposedException || error is InvalidOperationException )
                {   // the service was stopped
                }   // end: the service was stopped

            }   // end: void Serve

            /// <summary>a port on 127.0.0.1 that was free a moment ago and is closed now</summary>
            public static int FreePort( )
            {
                TcpListener probe = new TcpListener( IPAddress.Loopback, 0 );
                probe.Start( );
                int port = ( ( IPEndPoint ) probe.LocalEndpoint ).Port;
                probe.Stop( );
                return ( port );

            }   // end: int FreePort

            public void Dispose( )
            {
                listener.Stop( );

            }   // end: void Dispose

        }   // end: CrlService

    }   // end: TestAuthority
}   // end: namespace WindowsHelloDemo

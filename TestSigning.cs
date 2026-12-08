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

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace WindowsHelloDemo
{
    /// <summary>
    /// What signing a copy with the test certificate found.
    /// </summary>
    public sealed record SigningReport( bool CertificateCreated, string? Thumbprint, string? SignedCopy,
        string SignToolText, SignatureResult? Signed, SignatureResult? Tampered, string Text );

    /// <summary>
    /// Signs a copy of a program with a self-made test certificate and checks the result.
    /// The certificate lives in the store of the current user ( CurrentUser\My ), only for code signing, not a CA,
    /// valid for one year; its private key cannot be exported and never exists as a file. Windows does not trust it:
    /// the check of the signed copy must say "not trusted", a copy with one changed byte "changed after signing".
    /// signtool signs ( fixed arguments, no time stamp ) and starts only after its own signature was found valid.
    /// Nothing from the internet ( measured 08.12.26: signtool sign without a time stamp opens no connection ), except with a
    /// time stamp ( chapter 3e ): then signtool sends the hash of the signature to the time stamp server ( TimestampServer )
    /// and gets the signed time back. No administrator rights, no user interface, no message boxes.
    /// created on: 04.12.26
    /// last edit: 08.12.26
    /// </summary>
    public static class TestSigning
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.2.0";

        /// <summary>time stamp server of chapter 3e ( RFC 3161, DigiCert, address as DigiCert documents it, lower case )</summary>
        public const string TimestampServer = "http://timestamp.digicert.com";

        /// <summary>subject of the test certificate</summary>
        public const string Subject = "CN=Windows-Hello-Demo test certificate";

        /// <summary>folder of the signed copies</summary>
        public static string CopyFolder => Path.Combine( Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData ), "Windows-Hello-Demo", "signed" );

        const string codeSigning = "1.3.6.1.5.5.7.3.3";

        /// <summary>
        /// The program file of this demo ( Windows-Hello-Demo.exe ) in the folder of the program, null if it is missing.
        /// Not Environment.ProcessPath: started as "dotnet Windows-Hello-Demo.dll" that is dotnet.exe ( measured 04.12.26 ).
        /// </summary>
        public static string? OwnProgram( )
        {
            string path = Path.Combine( AppContext.BaseDirectory, typeof( TestSigning ).Assembly.GetName( ).Name + ".exe" );
            return ( File.Exists( path ) ? path : null );

        }   // end: string? OwnProgram

        /// <summary>
        /// The test certificates with a private key in the store of the current user.
        /// </summary>
        public static List<X509Certificate2> Find( )
        {
            using X509Store store = new X509Store( StoreName.My, StoreLocation.CurrentUser );
            store.Open( OpenFlags.ReadOnly );
            return ( store.Certificates
                .Where( c => c.Subject == Subject && c.HasPrivateKey )
                .ToList( ) );

        }   // end: List<X509Certificate2> Find

        /// <summary>
        /// Creates the test certificate in the store of the current user, the key cannot be exported.
        /// </summary>
        public static X509Certificate2 Create( )
        {
            using RSA key = RSA.Create( 3072 );
            CertificateRequest request = new CertificateRequest( Subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1 );
            request.CertificateExtensions.Add( new X509BasicConstraintsExtension( false, false, 0, true ) );
            request.CertificateExtensions.Add( new X509KeyUsageExtension( X509KeyUsageFlags.DigitalSignature, true ) );
            request.CertificateExtensions.Add( new X509EnhancedKeyUsageExtension( new OidCollection { new Oid( codeSigning ) }, false ) );
            request.CertificateExtensions.Add( new X509SubjectKeyIdentifierExtension( request.PublicKey, false ) );
            using X509Certificate2 temporary = request.CreateSelfSigned( DateTimeOffset.UtcNow.AddMinutes( -5 ), DateTimeOffset.UtcNow.AddYears( 1 ) );

            // the key of CreateSelfSigned lives only in memory: through a PFX in memory into a stored key that cannot be exported
            byte[ ] pfx = temporary.Export( X509ContentType.Pfx );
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

        }   // end: X509Certificate2 Create

        /// <summary>
        /// Removes every test certificate and its private key. Never throws.
        /// </summary>
        /// <returns>number removed and a note</returns>
        public static ( int removed, string note ) Delete( )
        {
            int removed = 0;
            List<string> notes = new List<string>( );
            try
            {
                using X509Store store = new X509Store( StoreName.My, StoreLocation.CurrentUser );
                store.Open( OpenFlags.ReadWrite );
                foreach ( X509Certificate2 certificate in store.Certificates.Where( c => c.Subject == Subject ).ToList( ) )
                {   // certificate and key
                    using RSA? key = certificate.GetRSAPrivateKey( );
                    store.Remove( certificate );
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
                    certificate.Dispose( );
                }   // end: certificate and key
            }
            catch ( Exception error )
            {   // say it
                notes.Add( "error: " + error.Message );
            }   // end: say it
            return ( removed, notes.Count == 0 ? "ok" : string.Join( "; ", notes ) );

        }   // end: Delete

        /// <summary>
        /// Removes the signed copies and their folder. A copy that is in use stays and is named. Never throws.
        /// </summary>
        /// <returns>number removed and a note</returns>
        public static ( int removed, string note ) DeleteCopies( )
        {
            int removed = 0;
            List<string> notes = new List<string>( );
            try
            {
                if ( !Directory.Exists( CopyFolder ) )
                    return ( 0, "ok" );
                foreach ( string file in Directory.GetFiles( CopyFolder ) )
                {   // each copy
                    try
                    {
                        File.Delete( file );
                        removed++;
                    }
                    catch ( Exception error ) when ( error is IOException || error is UnauthorizedAccessException )
                    {   // in use: it stays
                        notes.Add( "stays: " + Path.GetFileName( file ) + " ( " + error.Message + " )" );
                    }   // end: in use: it stays
                }   // end: each copy
                if ( notes.Count == 0 )
                    Directory.Delete( CopyFolder );
            }
            catch ( Exception error )
            {   // say it
                notes.Add( "error: " + error.Message );
            }   // end: say it
            return ( removed, notes.Count == 0 ? "ok" : string.Join( "; ", notes ) );

        }   // end: DeleteCopies

        /// <summary>
        /// Copies the program, signs the copy with the test certificate ( created if missing ), checks it, and checks a
        /// second copy with one changed byte. Never throws.
        /// </summary>
        /// <param name="source">program to copy, e.g. this program</param>
        public static SigningReport SignCopy( string source )
        {
            return ( SignCopy( source, null ) );

        }   // end: SigningReport SignCopy

        /// <summary>
        /// As SignCopy( source ), with a time stamp from the given server ( chapter 3e ); the copy is called "-stamped".
        /// Never throws.
        /// </summary>
        /// <param name="source">program to copy, e.g. this program</param>
        /// <param name="timestampServer">RFC 3161 server, e.g. TimestampServer; null = no time stamp</param>
        public static SigningReport SignCopy( string source, string? timestampServer )
        {
            bool created = false;
            string? thumbprint = null;
            string? copy = null;
            string toolText = "not started";
            SignatureResult? signed = null;
            SignatureResult? tampered = null;
            List<string> notes = new List<string>( );
            try
            {
                thumbprint = Thumbprint( out created );

                Directory.CreateDirectory( CopyFolder );
                string name = Path.GetFileNameWithoutExtension( source );
                copy = Path.Combine( CopyFolder, name + ( timestampServer == null ? "-signed" : "-stamped" ) + Path.GetExtension( source ) );
                File.Copy( source, copy, true );
                ( bool ok, string text ) = RunSign( copy, thumbprint, timestampServer );
                toolText = text;
                if ( !ok )
                    notes.Add( "not signed" );
                else
                {   // check the copy and a changed copy
                    signed = SignatureCheck.Check( copy );
                    string changed = Path.Combine( CopyFolder, name + "-signed-changed" + Path.GetExtension( source ) );
                    File.Copy( copy, changed, true );
                    ChangeOneByte( changed );
                    tampered = SignatureCheck.Check( changed );
                    File.Delete( changed );
                }   // end: check the copy and a changed copy
            }
            catch ( Exception error )
            {   // the demo goes on
                notes.Add( "error: " + error.Message );
            }   // end: the demo goes on
            return ( new SigningReport( created, thumbprint, copy, toolText, signed, tampered,
                notes.Count == 0 ? "ok" : string.Join( "; ", notes ) ) );

        }   // end: SigningReport SignCopy

        /// <summary>
        /// Thumbprint of the test certificate; creates it if it is missing ( chapters 3c and 3f ).
        /// </summary>
        /// <param name="created">true if it was created now</param>
        internal static string Thumbprint( out bool created )
        {
            created = false;
            List<X509Certificate2> found = Find( );
            X509Certificate2 certificate;
            if ( found.Count > 0 )
                certificate = found[ 0 ];
            else
            {   // first time
                certificate = Create( );
                created = true;
            }   // end: first time
            string thumbprint = certificate.Thumbprint;
            foreach ( X509Certificate2 c in found )
                c.Dispose( );
            if ( created )
                certificate.Dispose( );
            return ( thumbprint );

        }   // end: string Thumbprint

        /// <summary>
        /// The report as lines for the display.
        /// </summary>
        public static IEnumerable<string> Describe( SigningReport report )
        {
            yield return ( report.Thumbprint == null
                ? $"Test certificate: none ( {report.Text} )."
                : $"Test certificate '{Subject}' in CurrentUser\\My, {( report.CertificateCreated ? "created now" : "already there" )}, thumbprint {report.Thumbprint}." );
            yield return ( "signtool sign: " + report.SignToolText );
            if ( report.Signed != null && report.SignedCopy != null )
                yield return ( SignatureCheck.Describe( report.SignedCopy, report.Signed ) );
            if ( report.Tampered != null )
                yield return ( $"The same copy with one changed byte: {report.Tampered.Text}." );
            if ( report.Text != "ok" )
                yield return ( report.Text + "." );

        }   // end: IEnumerable<string> Describe

        /// <summary>
        /// signtool sign with fixed arguments: SHA256, certificate by thumbprint from CurrentUser\My, no time stamp, or with
        /// a time stamp: /tr server /td SHA256 ( chapter 3e )
        /// </summary>
        internal static ( bool ok, string text ) RunSign( string file, string thumbprint, string? timestampServer = null )
        {
            List<string> arguments = new List<string> { "sign", "/fd", "SHA256", "/sha1", thumbprint, "/s", "My" };
            if ( timestampServer != null )
                arguments.AddRange( new[ ] { "/tr", timestampServer, "/td", "SHA256" } );
            arguments.Add( file );
            SignToolAnswer answer = SignatureCheck.RunTool( arguments, 60, "Successfully signed" );
            return ( answer.Started && answer.ExitCode == 0, answer.Text );

        }   // end: RunSign

        /// <summary>
        /// changes one byte in the first quarter of the file, far away from the signature at its end
        /// </summary>
        internal static void ChangeOneByte( string file )
        {
            using FileStream stream = new FileStream( file, FileMode.Open, FileAccess.ReadWrite, FileShare.None );
            long position = stream.Length / 4;
            stream.Position = position;
            int value = stream.ReadByte( );
            stream.Position = position;
            stream.WriteByte( ( byte ) ( value ^ 0xFF ) );

        }   // end: void ChangeOneByte

    }   // end: TestSigning
}   // end: namespace WindowsHelloDemo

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
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace WindowsHelloDemo
{
    /// <summary>
    /// What a signature check found.
    /// </summary>
    public enum SignatureState
    {
        Valid,
        NotSigned,
        Tampered,
        NotTrusted,
        Expired,
        Revoked,
        Unreadable,
        Error
    }   // end: SignatureState

    /// <summary>
    /// Result of a signature check: only State == Valid counts as signed, Text explains every case.
    /// Catalog: the file carries no signature itself, a signed catalog of Windows lists its hash.
    /// Note: a second answer for the same file, e.g. the catalog besides the embedded signature, or null.
    /// RevocationChecked / RevocationBelowRoot: certificates of the signer's chain below the root whose revocation Windows
    /// reports as checked and not revoked ( pRevocationInfo of the chain element ), and how many there are;
    /// RevocationDetail: per certificate its name and what Windows reports.
    /// </summary>
    public sealed record SignatureResult( SignatureState State, string Text, bool Catalog,
        string? Signer, string? Issuer, int ChainLength, DateTime? TimeStamp, int Code, string? Note = null,
        int RevocationChecked = 0, int RevocationBelowRoot = 0, string? RevocationDetail = null )
    {
        /// <summary>true only for a valid signature</summary>
        public bool Valid => State == SignatureState.Valid;
    }   // end: SignatureResult

    /// <summary>
    /// Answer of signtool.exe from the Windows SDK.
    /// </summary>
    public sealed record SignToolAnswer( bool Started, int ExitCode, string Text );

    /// <summary>
    /// Checks the Authenticode signature of a file with WinVerifyTrust, the function signtool uses as well.
    /// Embedded signature first, then the catalogs of Windows. Only reads, no user interface, no message boxes.
    /// Check( path ): revocation is not checked; Windows is told to use only stored data instead of the internet
    /// ( WTD_CACHE_ONLY_URL_RETRIEVAL; measured 08.12.26: no connection and no fetch, also for chains whose revocation status
    /// was not stored, while signtool verify /pa fetched the OCSP answers of the whole chain for the same files ).
    /// Check( path, true ), chapter 3b: revocation of the whole chain, fetched from the internet if it is not stored. The note
    /// says what Windows reports for each certificate below the root ( revocation info of the chain element ), not only that
    /// the check was asked for ( R10b: a version without the revocation flags printed "checked" all the same ). Counted is
    /// the first simple chain; a signer that is a trusted root itself gets its own sentence ( R11 ). The chain is read with
    /// declared structures, for 32 and 64 bit ( R11; measured only with 64 bit ).
    /// signtool runs only from the folder of the Windows SDK and only after its own signature was found valid; one way for
    /// every call ( RunTool ): time limit, stop with children, check that it is gone.
    /// CheckInCatalog checks a file against one given catalog file ( chapter 3f ), not against the catalogs of Windows.
    /// A file that carries a signature which does not match its content ( e.g. a changed catalog ) is "NOT valid", in Check
    /// as in CheckInCatalog, although WinVerifyTrust answers "no signature" for it.
    /// A file that a catalog of Windows lists and that carries a signature of its own gets both answers ( measured 08.12.26 ):
    /// an embedded signature that is intact but not valid stays the result, the valid catalog is named beside it ( signtool /a
    /// takes the catalog ); an embedded signature that does not match is ignored by WinVerifyTrust, the catalog is the result
    /// and the broken signature is named beside it.
    /// Since 0.4.0 ( R12f ): the output of a tool that has ended is read through OutputAfterStop, the same way as cdb in
    /// chapter 4 ( before, a failed reader threw and the display said "could not run" although the tool had run and had an
    /// exit code ).
    /// created on: 02.12.26
    /// last edit: 09.12.26
    /// </summary>
    public static class SignatureCheck
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.4.0";

        // results of WinVerifyTrust
        const int TRUST_E_NOSIGNATURE = unchecked( ( int ) 0x800B0100 );
        const int TRUST_E_SUBJECT_FORM_UNKNOWN = unchecked( ( int ) 0x800B0003 );
        const int TRUST_E_PROVIDER_UNKNOWN = unchecked( ( int ) 0x800B0001 );
        const int TRUST_E_SUBJECT_NOT_TRUSTED = unchecked( ( int ) 0x800B0004 );
        const int TRUST_E_BAD_DIGEST = unchecked( ( int ) 0x80096010 );
        const int TRUST_E_EXPLICIT_DISTRUST = unchecked( ( int ) 0x800B0111 );
        const int CERT_E_EXPIRED = unchecked( ( int ) 0x800B0101 );
        const int CERT_E_UNTRUSTEDROOT = unchecked( ( int ) 0x800B0109 );
        const int CERT_E_CHAINING = unchecked( ( int ) 0x800B010A );
        const int CERT_E_REVOKED = unchecked( ( int ) 0x800B010C );
        const int CERT_E_WRONG_USAGE = unchecked( ( int ) 0x800B0110 );
        const int CRYPT_E_SECURITY_SETTINGS = unchecked( ( int ) 0x80092026 );
        const int CRYPT_E_NO_REVOCATION_CHECK = unchecked( ( int ) 0x80092012 );
        const int CRYPT_E_REVOCATION_OFFLINE = unchecked( ( int ) 0x80092013 );

        const uint WTD_UI_NONE = 2;
        const uint WTD_REVOKE_NONE = 0;
        const uint WTD_REVOKE_WHOLECHAIN = 1;
        const uint WTD_REVOCATION_CHECK_CHAIN = 0x40;
        const uint WTD_CHOICE_FILE = 1;
        const uint WTD_CHOICE_CATALOG = 2;
        const uint WTD_STATEACTION_VERIFY = 1;
        const uint WTD_STATEACTION_CLOSE = 2;
        const uint WTD_REVOCATION_CHECK_NONE = 0x10;
        const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000;

        // WINTRUST_ACTION_GENERIC_VERIFY_V2
        static readonly Guid verifyV2 = new Guid( "00AAC56B-CD44-11d0-8CC2-00C04FC295EE" );

        /// <summary>
        /// Checks the signature of a file. Never throws: every problem comes back as a result with a text.
        /// </summary>
        /// <param name="path">file to check</param>
        public static SignatureResult Check( string path )
        {
            return ( Check( path, false ) );

        }   // end: SignatureResult Check

        /// <summary>
        /// Checks the signature of a file; online = true also checks the revocation of the whole chain and fetches it from the
        /// internet if Windows has not stored it ( chapter 3b ). Never throws.
        /// </summary>
        /// <param name="path">file to check</param>
        /// <param name="online">false: only stored data, no revocation check ( measured 08.12.26: no connection ); true: revocation online</param>
        public static SignatureResult Check( string path, bool online )
        {
            SignatureResult result = CheckCore( path, online );
            if ( online && result.State == SignatureState.Valid )
            {   // say what Windows reports about the revocation, not what was asked for ( R10b )
                string checkedText = RevocationNote( result );
                result = result with { Note = result.Note == null ? checkedText : result.Note + "; " + checkedText };
            }   // end: say what Windows reports about the revocation
            return ( result );

        }   // end: SignatureResult Check

        /// <summary>
        /// the sentence about the revocation of a valid result of the online check; a signer that is a root itself has no
        /// certificate below the root, Windows does not check the revocation of a root ( R11, P2 )
        /// </summary>
        internal static string RevocationNote( SignatureResult result )
        {
            if ( result.RevocationBelowRoot == 0 && result.ChainLength == 1 )
                return ( "the signer is a trusted root itself; Windows does not check the revocation of a root" );
            return ( result.RevocationBelowRoot > 0 && result.RevocationChecked == result.RevocationBelowRoot
                ? $"the revocation was checked for all {result.RevocationBelowRoot} certificates below the root: not revoked"
                : $"the revocation was NOT confirmed: checked for {result.RevocationChecked} of {result.RevocationBelowRoot} certificates below the root ( {result.RevocationDetail ?? "no chain"} )" );

        }   // end: string RevocationNote

        static SignatureResult CheckCore( string path, bool online )
        {
            if ( string.IsNullOrWhiteSpace( path ) )
                return ( Simple( SignatureState.Unreadable, "no file given" ) );
            string file;
            try
            {
                file = Path.GetFullPath( path );
                if ( !File.Exists( file ) )
                    return ( Simple( SignatureState.Unreadable, "file not found" ) );
                using FileStream test = new FileStream( file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete );
                if ( test.Length == 0 )
                    return ( Simple( SignatureState.Unreadable, "the file is empty" ) );
            }
            catch ( Exception error )
            {   // locked, no access, invalid name
                return ( Simple( SignatureState.Unreadable, "the file cannot be read: " + error.Message ) );
            }   // end: locked, no access, invalid name

            try
            {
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

                // WinVerifyTrust says "no signature" also for a signature that does not match the content: of a catalog file
                // ( measured 04.12.26, F6 ) and of a program file ( measured 08.12.26, G7 ); a signer in the file tells them apart
                bool broken = code == TRUST_E_NOSIGNATURE && ( HasSigner( file ) || HasEmbeddedSignature( file ) );

                // no valid signature of its own: maybe a catalog of Windows lists the file
                int? catalogCode = VerifyCatalog( file, out SignerData catalogSigner, online );
                if ( catalogCode != null )
                {   // the catalog is the result; a broken signature in the file is named beside it ( G7 )
                    SignatureResult listed = Result( catalogCode.Value, true, catalogSigner );
                    return ( broken ? listed with { Note = "the file also carries a signature of its own that does not match its content" } : listed );
                }   // end: the catalog is the result
                if ( broken )
                    return ( new SignatureResult( SignatureState.Tampered, "NOT valid, the file carries a signature that does not match its content",
                        false, null, null, 0, null, code ) );
                return ( new SignatureResult( SignatureState.NotSigned, code == TRUST_E_NOSIGNATURE
                    ? "not signed: no signature in the file and no catalog of Windows lists it"
                    : "not signed: this kind of file cannot carry a signature and no catalog of Windows lists it",
                    false, null, null, 0, null, code ) );
            }
            catch ( Exception error )
            {   // never report a signature that was not checked
                return ( Simple( SignatureState.Error, "check failed: " + error.Message ) );
            }   // end: never report a signature that was not checked

        }   // end: SignatureResult CheckCore

        /// <summary>
        /// Checks a file against one given catalog file: is its hash listed there, and is the catalog validly signed?
        /// The catalog does not have to be installed in Windows. Never throws: every problem comes back as a result with a text.
        /// </summary>
        /// <param name="path">file to check</param>
        /// <param name="catalogPath">catalog file ( .cat )</param>
        public static SignatureResult CheckInCatalog( string path, string catalogPath )
        {
            if ( string.IsNullOrWhiteSpace( path ) || string.IsNullOrWhiteSpace( catalogPath ) )
                return ( Simple( SignatureState.Unreadable, "no file or no catalog given" ) );
            string file;
            string catalogFile;
            try
            {
                file = Path.GetFullPath( path );
                catalogFile = Path.GetFullPath( catalogPath );
                if ( !File.Exists( file ) )
                    return ( Simple( SignatureState.Unreadable, "file not found" ) );
                if ( !File.Exists( catalogFile ) )
                    return ( Simple( SignatureState.Unreadable, "catalog not found" ) );
            }
            catch ( Exception error )
            {   // invalid name
                return ( Simple( SignatureState.Unreadable, "the file or the catalog cannot be read: " + error.Message ) );
            }   // end: invalid name

            try
            {
                if ( !CryptCATAdminAcquireContext2( out IntPtr admin, IntPtr.Zero, "SHA256", IntPtr.Zero, 0 ) )
                    return ( Simple( SignatureState.Error, $"check failed: no SHA256 context ( error {Marshal.GetLastWin32Error( )} )" ) );
                try
                {
                    byte[ ]? hash = FileHash( admin, file );
                    if ( hash == null )
                        return ( Simple( SignatureState.Unreadable, "the hash of the file cannot be calculated" ) );
                    string tag = Convert.ToHexString( hash );
                    IntPtr catalog = CryptCATOpen( catalogFile, CRYPTCAT_OPEN_EXISTING, IntPtr.Zero, 0, 0 );
                    if ( catalog == INVALID_HANDLE_VALUE )
                        return ( Simple( SignatureState.Unreadable, $"the catalog cannot be read ( error {Marshal.GetLastWin32Error( )} )" ) );
                    try
                    {
                        if ( CryptCATGetMemberInfo( catalog, tag ) == IntPtr.Zero )
                            return ( new SignatureResult( SignatureState.NotSigned, "not listed in this catalog ( its hash is not in it )",
                                true, null, null, 0, null, 0 ) );
                    }
                    finally
                    {
                        CryptCATClose( catalog );
                    }
                    int code = VerifyCatalogMember( admin, catalogFile, file, hash, out SignerData signer );
                    // WinVerifyTrust says "no signature" also when the signature of the catalog does not match its content
                    // ( measured 04.12.26 ): a signer in the file tells the two apart
                    if ( code == TRUST_E_NOSIGNATURE && HasSigner( catalogFile ) )
                        return ( new SignatureResult( SignatureState.Tampered, "NOT valid, the catalog carries a signature that does not match its content",
                            true, null, null, 0, null, code ) );
                    if ( code == TRUST_E_NOSIGNATURE )
                        return ( new SignatureResult( SignatureState.NotSigned, "listed in this catalog, but the catalog is not signed",
                            true, null, null, 0, null, code ) );
                    return ( Result( code, true, signer ) );
                }
                finally
                {
                    CryptCATAdminReleaseContext( admin, 0 );
                }
            }
            catch ( Exception error ) when ( error is IOException || error is UnauthorizedAccessException )
            {   // locked, no access: as in Check
                return ( Simple( SignatureState.Unreadable, "the file cannot be read: " + error.Message ) );
            }   // end: locked, no access: as in Check
            catch ( Exception error )
            {   // never report a signature that was not checked
                return ( Simple( SignatureState.Error, "check failed: " + error.Message ) );
            }   // end: never report a signature that was not checked

        }   // end: SignatureResult CheckInCatalog

        /// <summary>
        /// true if the file is a signed message ( PKCS #7 ) with at least one signer, whether the signature is valid or not.
        /// Only a file that begins like one ( ASN.1 sequence, 0x30 ) is read as a whole; a program file ( "MZ" ) is not.
        /// </summary>
        static bool HasSigner( string file )
        {
            try
            {
                using ( FileStream start = new FileStream( file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete ) )
                    if ( start.ReadByte( ) != 0x30 )
                        return ( false );
                System.Security.Cryptography.Pkcs.SignedCms message = new System.Security.Cryptography.Pkcs.SignedCms( );
                message.Decode( File.ReadAllBytes( file ) );
                return ( message.SignerInfos.Count > 0 );
            }
            catch ( System.Security.Cryptography.CryptographicException )
            {   // not a signed message
                return ( false );
            }   // end: not a signed message

        }   // end: bool HasSigner

        /// <summary>
        /// true if a program file ( "MZ", PE ) has an entry in its certificate table, whether the signature there is valid or not.
        /// Reads only the headers.
        /// </summary>
        static bool HasEmbeddedSignature( string file )
        {
            try
            {
                using FileStream stream = new FileStream( file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete );
                using BinaryReader reader = new BinaryReader( stream );
                if ( stream.Length < 0x40 || reader.ReadUInt16( ) != 0x5A4D )
                    return ( false );
                stream.Position = 0x3C;
                long pe = reader.ReadInt32( );
                if ( pe <= 0 || pe + 24 + 2 > stream.Length )
                    return ( false );
                stream.Position = pe;
                if ( reader.ReadUInt32( ) != 0x00004550 )
                    return ( false );
                long optional = pe + 24;
                stream.Position = optional;
                ushort magic = reader.ReadUInt16( );
                long directory = optional + ( magic == 0x20B ? 112 : 96 ) + 4 * 8;   // entry 4: certificate table
                if ( directory + 8 > stream.Length )
                    return ( false );
                stream.Position = directory;
                uint start = reader.ReadUInt32( );
                uint size = reader.ReadUInt32( );
                return ( start > 0 && size > 8 && start + ( long ) size <= stream.Length );
            }
            catch ( Exception error ) when ( error is IOException || error is UnauthorizedAccessException )
            {   // unreadable: no statement
                return ( false );
            }   // end: unreadable: no statement

        }   // end: bool HasEmbeddedSignature

        /// <summary>
        /// The result in one line of words, for the display.
        /// </summary>
        public static string Describe( string path, SignatureResult result )
        {
            string text = $"Signature of '{Path.GetFileName( path )}': {result.Text}";
            if ( result.State != SignatureState.Unreadable && result.State != SignatureState.NotSigned )
                text += result.Catalog ? ", found in a catalog of Windows" : ", embedded in the file";
            if ( result.Signer != null )
                text += $". Signer: {result.Signer}, issued by {result.Issuer}, chain of {result.ChainLength} certificates";
            if ( result.Signer != null )
                text += result.TimeStamp != null ? $". Time stamp: {result.TimeStamp.Value.ToLocalTime( ):dd.MM.yyyy HH:mm:ss}" : ". No time stamp";
            if ( result.Note != null )
                text += ". Besides: " + result.Note;
            return ( text + "." );

        }   // end: string Describe

        /// <summary>
        /// Path of signtool.exe in the Windows SDK ( newest version ), null if the SDK is missing.
        /// </summary>
        public static string? SignToolPath( )
        {
            return ( SdkToolPath( "signtool.exe" ) );

        }   // end: string SignToolPath

        /// <summary>
        /// Path of a tool in the Windows SDK ( newest version, e.g. signtool.exe or makecat.exe ), null if it is missing.
        /// </summary>
        internal static string? SdkToolPath( string name )
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey( RegistryHive.LocalMachine, RegistryView.Registry32 );
            using RegistryKey? roots = baseKey.OpenSubKey( @"SOFTWARE\Microsoft\Windows Kits\Installed Roots" );
            if ( roots?.GetValue( "KitsRoot10" ) is not string kitsRoot )
                return ( null );
            string bin = Path.Combine( kitsRoot, "bin" );
            if ( !Directory.Exists( bin ) )
                return ( null );
            string platform = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            return ( Directory.GetDirectories( bin, "10.*" )
                .Where( folder => Version.TryParse( Path.GetFileName( folder ), out _ ) )
                .OrderByDescending( folder => Version.Parse( Path.GetFileName( folder ) ) )
                .Select( folder => Path.Combine( folder, platform, name ) )
                .FirstOrDefault( File.Exists ) );

        }   // end: string SdkToolPath

        /// <summary>
        /// Lets signtool check the same file ( "verify /pa /a" ), for comparison. Fixed arguments, the file
        /// goes in as one argument. Time limit 30 s, no window. Never throws.
        /// </summary>
        public static SignToolAnswer RunSignTool( string path )
        {
            try
            {
                if ( string.IsNullOrWhiteSpace( path ) )
                    return ( new SignToolAnswer( false, -1, "not started: no file given" ) );
                string file = Path.GetFullPath( path );
                return ( RunTool( new[ ] { "verify", "/pa", "/a", file }, 30, "Successfully verified" ) );
            }
            catch ( Exception error )
            {   // the demo goes on
                return ( new SignToolAnswer( false, -1, "could not run: " + error.Message ) );
            }   // end: the demo goes on

        }   // end: SignToolAnswer RunSignTool

        /// <summary>
        /// Starts signtool from the Windows SDK with fixed arguments, only after its own signature was found valid.
        /// Time limits come from measurements ( 04.12.26, LAPTOP25: verify 40 - 70 ms when warm; a revocation fetch over
        /// the network can take seconds, not measured ). After the limit signtool and its children are stopped, then it is
        /// checked that they are really gone. The answer names the duration. Never throws.
        /// </summary>
        /// <param name="arguments">fixed arguments, each one goes in as one argument</param>
        /// <param name="limitSeconds">time limit in seconds</param>
        /// <param name="success">start of the line signtool writes on success</param>
        /// <param name="name">tool in the Windows SDK, signtool.exe if not given</param>
        /// <param name="folder">working folder of the tool, the current one if not given</param>
        internal static SignToolAnswer RunTool( IEnumerable<string> arguments, int limitSeconds, string success, string name = "signtool.exe",
            string? folder = null )
        {
            try
            {
                string? tool = SdkToolPath( name );
                if ( tool == null )
                    return ( new SignToolAnswer( false, -1, $"not found: no {name} in the Windows SDK for this platform" ) );
                SignatureResult own = Check( tool );
                if ( !own.Valid )
                    return ( new SignToolAnswer( false, -1, "not started, its own signature is not valid: " + own.Text ) );
                return ( RunCheckedIn( tool, arguments, limitSeconds, success, folder ) );
            }
            catch ( Exception error )
            {   // the demo goes on
                return ( new SignToolAnswer( false, -1, "could not run: " + error.Message ) );
            }   // end: the demo goes on

        }   // end: SignToolAnswer RunTool

        /// <summary>
        /// runs a program whose signature was already checked: time limit, stop with children, check that it is gone.
        /// No caller in the demo; the test of the time limit calls it ( SignierTest, through reflection ).
        /// </summary>
        static SignToolAnswer RunChecked( string tool, IEnumerable<string> arguments, int limitSeconds, string success )
        {
            return ( RunCheckedIn( tool, arguments, limitSeconds, success, null ) );

        }   // end: SignToolAnswer RunChecked

        /// <summary>
        /// as RunChecked, in the given working folder ( null: the current one )
        /// </summary>
        static SignToolAnswer RunCheckedIn( string tool, IEnumerable<string> arguments, int limitSeconds, string success, string? folder )
        {
            ProcessStartInfo start = new ProcessStartInfo( tool )
            {
                WorkingDirectory = folder ?? "",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach ( string argument in arguments )
                start.ArgumentList.Add( argument );
            Stopwatch watch = Stopwatch.StartNew( );
            using Process process = Process.Start( start )
                ?? throw new InvalidOperationException( "the process did not start" );
            int id = process.Id;
            Task<string> output = process.StandardOutput.ReadToEndAsync( );
            Task<string> errors = process.StandardError.ReadToEndAsync( );
            if ( !process.WaitForExit( limitSeconds * 1000 ) )
            {   // hangs: stop it with its children and wait until it is gone
                try
                {
                    process.Kill( true );
                }
                catch ( InvalidOperationException )
                {   // ended in the meantime
                }   // end: ended in the meantime
                bool gone = process.WaitForExit( 5000 );
                return ( new SignToolAnswer( true, -1, gone
                    ? $"time limit of {limitSeconds} s reached, stopped"
                    : $"time limit of {limitSeconds} s reached, stop requested, still running ( pid {id} )" ) );
            }   // end: hangs: stop it with its children and wait until it is gone
            long milliseconds = watch.ElapsedMilliseconds;
            return ( new SignToolAnswer( true, process.ExitCode, EndedText( process.ExitCode, milliseconds, output, errors, success, 5000 ) ) );

        }   // end: SignToolAnswer RunCheckedIn

        /// <summary>
        /// The text for a tool that has ended: exit code, time and the line that says most ( "SignTool Error", the success
        /// line, else the last line ). Waits at most ms for the output. Never throws ( since 0.4.0, R12f ): a reader that
        /// is still reading gives "output not complete", a failed output "output could not be read"; a failed error output
        /// alone only loses its lines.
        /// </summary>
        public static string EndedText( int exitCode, long milliseconds, Task<string> output, Task<string> errors, string success, int ms )
        {
            string start = $"exit code {exitCode} after {milliseconds} ms, ";
            string? text = OutputAfterStop( output, errors, ms );
            if ( !output.IsCompleted || !errors.IsCompleted )
                return ( start + "output not complete after "
                    + ( ms / 1000.0 ).ToString( "0.#", System.Globalization.CultureInfo.InvariantCulture ) + " s ( another process holds it )" );
            if ( text == null )
                return ( start + "output could not be read" );
            if ( errors.Status == TaskStatus.RanToCompletion )
                text += "\n" + errors.Result;
            string[ ] lines = text.Split( '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
            string line = lines.FirstOrDefault( l => l.StartsWith( "SignTool Error", StringComparison.OrdinalIgnoreCase ) )
                ?? lines.FirstOrDefault( l => l.StartsWith( success, StringComparison.OrdinalIgnoreCase ) )
                ?? lines.LastOrDefault( )
                ?? "no output";
            return ( start + line );

        }   // end: string EndedText

        /// <summary>
        /// The output of a tool once both readers have ended, at most ms milliseconds of waiting; null when the output was
        /// not read to its end ( still reading, failed or canceled ). A failed reading of the error output alone does not
        /// count. Never throws ( since DumpCheck 0.3.1, R12e: Task.WaitAll throws when a reader failed; here since 0.4.0, R12f,
        /// for chapter 3 and chapter 4 ).
        /// </summary>
        public static string? OutputAfterStop( Task<string> output, Task errors, int ms )
        {
            try
            {
                Task.WaitAll( new Task[ ] { output, errors }, ms );
            }
            catch ( AggregateException )
            {   // a reader failed: decided below by the state of the output
            }   // end: a reader failed
            return ( output.Status == TaskStatus.RanToCompletion ? output.Result : null );

        }   // end: string? OutputAfterStop

        // ---------------------------------------------     WinVerifyTrust

        /// <summary>
        /// signer as read from the state of WinVerifyTrust
        /// </summary>
        readonly record struct SignerData( string? Signer, string? Issuer, int ChainLength, DateTime? TimeStamp,
            int RevocationChecked = 0, int RevocationBelowRoot = 0, string? RevocationDetail = null );

        /// <summary>
        /// checks the signature embedded in the file
        /// </summary>
        static int VerifyFile( string file, out SignerData signer, bool online = false )
        {
            IntPtr pathText = Marshal.StringToHGlobalUni( file );
            WINTRUST_FILE_INFO fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = ( uint ) Marshal.SizeOf<WINTRUST_FILE_INFO>( ),
                pcwszFilePath = pathText
            };
            IntPtr info = Marshal.AllocHGlobal( Marshal.SizeOf<WINTRUST_FILE_INFO>( ) );
            try
            {
                Marshal.StructureToPtr( fileInfo, info, false );
                return ( Verify( WTD_CHOICE_FILE, info, out signer, online ) );
            }
            finally
            {
                Marshal.FreeHGlobal( info );
                Marshal.FreeHGlobal( pathText );
            }

        }   // end: int VerifyFile

        /// <summary>
        /// looks for the hash of the file in the catalogs of Windows ( SHA256, then SHA1 ) and checks that catalog
        /// </summary>
        /// <returns>result of WinVerifyTrust, null if no catalog lists the file</returns>
        static int? VerifyCatalog( string file, out SignerData signer, bool online = false )
        {
            signer = default;
            foreach ( string algorithm in new[ ] { "SHA256", "SHA1" } )
            {   // newer catalogs use SHA256
                if ( !CryptCATAdminAcquireContext2( out IntPtr admin, IntPtr.Zero, algorithm, IntPtr.Zero, 0 ) )
                    continue;
                IntPtr catalog = IntPtr.Zero;
                try
                {
                    byte[ ]? hash = FileHash( admin, file );
                    if ( hash == null )
                        continue;
                    catalog = CryptCATAdminEnumCatalogFromHash( admin, hash, ( uint ) hash.Length, 0, IntPtr.Zero );
                    if ( catalog == IntPtr.Zero )
                        continue;
                    CATALOG_INFO catalogInfo = new CATALOG_INFO { cbStruct = ( uint ) Marshal.SizeOf<CATALOG_INFO>( ) };
                    if ( !CryptCATCatalogInfoFromContext( catalog, ref catalogInfo, 0 ) )
                        continue;
                    return ( VerifyCatalogMember( admin, catalogInfo.wszCatalogFile, file, hash, out signer, online ) );
                }
                finally
                {
                    if ( catalog != IntPtr.Zero )
                        CryptCATAdminReleaseCatalogContext( admin, catalog, 0 );
                    CryptCATAdminReleaseContext( admin, 0 );
                }
            }   // end: newer catalogs use SHA256
            return ( null );

        }   // end: int? VerifyCatalog

        /// <summary>
        /// hash of the file as the catalogs store it, null if it cannot be calculated
        /// </summary>
        static byte[ ]? FileHash( IntPtr admin, string file )
        {
            using SafeFileHandle handle = File.OpenHandle( file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete );
            uint size = 0;
            CryptCATAdminCalcHashFromFileHandle2( admin, handle, ref size, null, 0 );
            if ( size == 0 )
                return ( null );
            byte[ ] hash = new byte[ size ];
            return ( CryptCATAdminCalcHashFromFileHandle2( admin, handle, ref size, hash, 0 ) ? hash : null );

        }   // end: byte[] FileHash

        /// <summary>
        /// checks the file as a member of the given catalog
        /// </summary>
        static int VerifyCatalogMember( IntPtr admin, string catalogFile, string file, byte[ ] hash, out SignerData signer, bool online = false )
        {
            IntPtr catalogText = Marshal.StringToHGlobalUni( catalogFile );
            IntPtr tagText = Marshal.StringToHGlobalUni( Convert.ToHexString( hash ) );
            IntPtr fileText = Marshal.StringToHGlobalUni( file );
            IntPtr hashCopy = Marshal.AllocHGlobal( hash.Length );
            IntPtr info = Marshal.AllocHGlobal( Marshal.SizeOf<WINTRUST_CATALOG_INFO>( ) );
            try
            {
                Marshal.Copy( hash, 0, hashCopy, hash.Length );
                WINTRUST_CATALOG_INFO catalogInfo = new WINTRUST_CATALOG_INFO
                {
                    cbStruct = ( uint ) Marshal.SizeOf<WINTRUST_CATALOG_INFO>( ),
                    pcwszCatalogFilePath = catalogText,
                    pcwszMemberTag = tagText,
                    pcwszMemberFilePath = fileText,
                    pbCalculatedFileHash = hashCopy,
                    cbCalculatedFileHash = ( uint ) hash.Length,
                    hCatAdmin = admin
                };
                Marshal.StructureToPtr( catalogInfo, info, false );
                return ( Verify( WTD_CHOICE_CATALOG, info, out signer, online ) );
            }
            finally
            {
                Marshal.FreeHGlobal( info );
                Marshal.FreeHGlobal( hashCopy );
                Marshal.FreeHGlobal( fileText );
                Marshal.FreeHGlobal( tagText );
                Marshal.FreeHGlobal( catalogText );
            }

        }   // end: int VerifyCatalogMember

        /// <summary>
        /// one call of WinVerifyTrust: verify, read the signer, close the state
        /// </summary>
        static int Verify( uint choice, IntPtr info, out SignerData signer, bool online = false )
        {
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
            if ( online )
            {   // chapter 3b: revocation of the whole chain, fetched from the internet if Windows has not stored it
                data.fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN;
                data.dwProvFlags = WTD_REVOCATION_CHECK_CHAIN;
            }   // end: chapter 3b
            Guid action = verifyV2;
            int code = WinVerifyTrust( IntPtr.Zero, ref action, ref data );
            try
            {
                signer = ReadSigner( data.hWVTStateData );
            }
            finally
            {
                data.dwStateAction = WTD_STATEACTION_CLOSE;
                WinVerifyTrust( IntPtr.Zero, ref action, ref data );
            }
            return ( code );

        }   // end: int Verify

        /// <summary>
        /// first signer, its certificate and its time stamp ( counter signer ), as far as available
        /// </summary>
        static SignerData ReadSigner( IntPtr state )
        {
            if ( state == IntPtr.Zero )
                return ( default );
            IntPtr provider = WTHelperProvDataFromStateData( state );
            if ( provider == IntPtr.Zero )
                return ( default );
            IntPtr signerPointer = WTHelperGetProvSignerFromChain( provider, 0, false, 0 );
            if ( signerPointer == IntPtr.Zero )
                return ( default );
            CRYPT_PROVIDER_SGNR signer = Marshal.PtrToStructure<CRYPT_PROVIDER_SGNR>( signerPointer );
            string? name = null;
            string? issuer = null;
            IntPtr certPointer = WTHelperGetProvCertFromChain( signerPointer, 0 );
            if ( certPointer != IntPtr.Zero )
            {   // certificate of the signer
                CRYPT_PROVIDER_CERT cert = Marshal.PtrToStructure<CRYPT_PROVIDER_CERT>( certPointer );
                if ( cert.pCert != IntPtr.Zero )
                {
                    using X509Certificate2 certificate = new X509Certificate2( cert.pCert );
                    name = certificate.GetNameInfo( X509NameType.SimpleName, false );
                    issuer = certificate.GetNameInfo( X509NameType.SimpleName, true );
                }
            }   // end: certificate of the signer
            DateTime? timeStamp = null;
            if ( signer.csCounterSigners > 0 && signer.pasCounterSigners != IntPtr.Zero )
            {   // the time stamp is a counter signature
                CRYPT_PROVIDER_SGNR counter = Marshal.PtrToStructure<CRYPT_PROVIDER_SGNR>( signer.pasCounterSigners );
                long ticks = ( ( long ) counter.sftVerifyAsOf.dwHighDateTime << 32 ) | counter.sftVerifyAsOf.dwLowDateTime;
                if ( ticks > 0 )
                    timeStamp = DateTime.FromFileTimeUtc( ticks );
            }   // end: the time stamp is a counter signature
            ( int revocationChecked, int belowRoot, string? detail ) = RevocationOfChain( signer.pChainContext );
            return ( new SignerData( name, issuer, ( int ) signer.csCertChain, timeStamp, revocationChecked, belowRoot, detail ) );

        }   // end: SignerData ReadSigner

        /// <summary>
        /// counts the certificates below the root of the first simple chain and those whose element carries a revocation
        /// info with result 0 ( checked, not revoked ); further simple chains ( through a trust list ) are not counted.
        /// The structures are read with their declarations, so the layout fits 32 and 64 bit ( R11, P1; before: x64 offsets )
        /// </summary>
        static ( int checkedCount, int belowRoot, string? detail ) RevocationOfChain( IntPtr chainContext )
        {
            if ( chainContext == IntPtr.Zero )
                return ( 0, 0, null );
            CERT_CHAIN_CONTEXT context = Marshal.PtrToStructure<CERT_CHAIN_CONTEXT>( chainContext );
            if ( context.cChain < 1 || context.rgpChain == IntPtr.Zero )
                return ( 0, 0, null );
            CERT_SIMPLE_CHAIN simple = Marshal.PtrToStructure<CERT_SIMPLE_CHAIN>( Marshal.ReadIntPtr( context.rgpChain ) );
            int elements = ( int ) simple.cElement;
            int checkedCount = 0;
            List<string> parts = new List<string>( );
            for ( int i = 0; i < elements - 1; i++ )
            {   // the last element is the root
                CERT_CHAIN_ELEMENT element = Marshal.PtrToStructure<CERT_CHAIN_ELEMENT>( Marshal.ReadIntPtr( simple.rgpElement, i * IntPtr.Size ) );
                IntPtr certificate = element.pCertContext;
                uint errorStatus = element.TrustStatus.dwErrorStatus;
                IntPtr revocation = element.pRevocationInfo;
                string name = "?";
                if ( certificate != IntPtr.Zero )
                {   // name of the certificate of this element
                    using X509Certificate2 x = new X509Certificate2( certificate );
                    name = x.GetNameInfo( X509NameType.SimpleName, false );
                }   // end: name of the certificate of this element
                string state;
                if ( revocation == IntPtr.Zero )
                    state = "no revocation info";
                else
                {   // CERT_REVOCATION_INFO.dwRevocationResult
                    int result = ( int ) Marshal.PtrToStructure<CERT_REVOCATION_INFO>( revocation ).dwRevocationResult;
                    if ( result == 0 )
                        checkedCount++;
                    state = result == 0 ? "checked, not revoked" : $"result 0x{result:X8}";
                }   // end: CERT_REVOCATION_INFO.dwRevocationResult
                if ( errorStatus != 0 )
                    state += $", chain status 0x{errorStatus:X}";
                parts.Add( name + ": " + state );
            }   // end: the last element is the root
            return ( checkedCount, Math.Max( 0, elements - 1 ), parts.Count == 0 ? null : string.Join( " | ", parts ) );

        }   // end: ( int, int, string? ) RevocationOfChain

        /// <summary>
        /// result code of WinVerifyTrust in words
        /// </summary>
        static SignatureResult Result( int code, bool catalog, SignerData signer )
        {
            ( SignatureState state, string text ) = code switch
            {   // result in words
                0 => ( SignatureState.Valid, "valid" ),
                TRUST_E_BAD_DIGEST => ( SignatureState.Tampered, "NOT valid, the file was changed after signing ( the hash does not match )" ),
                CERT_E_UNTRUSTEDROOT => ( SignatureState.NotTrusted, "NOT valid, the chain ends in a root that Windows does not trust" ),
                CERT_E_CHAINING => ( SignatureState.NotTrusted, "NOT valid, the chain of certificates is incomplete" ),
                TRUST_E_EXPLICIT_DISTRUST => ( SignatureState.NotTrusted, "NOT valid, the certificate is explicitly distrusted" ),
                TRUST_E_SUBJECT_NOT_TRUSTED => ( SignatureState.NotTrusted, "NOT valid, the signer is not trusted" ),
                CERT_E_WRONG_USAGE => ( SignatureState.NotTrusted, "NOT valid, the certificate is not meant for signing code" ),
                CERT_E_EXPIRED => ( SignatureState.Expired, "NOT valid, the certificate has expired and there is no valid time stamp" ),
                CERT_E_REVOKED => ( SignatureState.Revoked, "NOT valid, the certificate was revoked" ),
                CRYPT_E_SECURITY_SETTINGS => ( SignatureState.Error, "NOT checked, blocked by the security settings of this computer" ),
                CRYPT_E_REVOCATION_OFFLINE => ( SignatureState.Error, "NOT checked, the revocation status could not be fetched ( offline or the server does not answer )" ),
                CRYPT_E_NO_REVOCATION_CHECK => ( SignatureState.Error, "NOT checked, the revocation status cannot be checked for this certificate" ),
                _ => ( SignatureState.Error, $"NOT valid, error 0x{code:X8}" )
            };   // end: result in words
            return ( new SignatureResult( state, text, catalog, signer.Signer, signer.Issuer, signer.ChainLength, signer.TimeStamp, code,
                null, signer.RevocationChecked, signer.RevocationBelowRoot, signer.RevocationDetail ) );

        }   // end: SignatureResult Result

        static SignatureResult Simple( SignatureState state, string text )
        {
            return ( new SignatureResult( state, text, false, null, null, 0, null, 0 ) );

        }   // end: SignatureResult Simple

        // ---------------------------------------------     native declarations ( wintrust.dll )

        [StructLayout( LayoutKind.Sequential )]
        struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public IntPtr pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }   // end: WINTRUST_FILE_INFO

        [StructLayout( LayoutKind.Sequential )]
        struct WINTRUST_CATALOG_INFO
        {
            public uint cbStruct;
            public uint dwCatalogVersion;
            public IntPtr pcwszCatalogFilePath;
            public IntPtr pcwszMemberTag;
            public IntPtr pcwszMemberFilePath;
            public IntPtr hMemberFile;
            public IntPtr pbCalculatedFileHash;
            public uint cbCalculatedFileHash;
            public IntPtr pcCatalogContext;
            public IntPtr hCatAdmin;
        }   // end: WINTRUST_CATALOG_INFO

        [StructLayout( LayoutKind.Sequential )]
        struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pInfo;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }   // end: WINTRUST_DATA

        // FILETIME has the alignment of a DWORD, a long would move the following fields
        [StructLayout( LayoutKind.Sequential )]
        struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }   // end: FILETIME

        [StructLayout( LayoutKind.Sequential )]
        struct CRYPT_PROVIDER_SGNR
        {
            public uint cbStruct;
            public FILETIME sftVerifyAsOf;
            public uint csCertChain;
            public IntPtr pasCertChain;
            public uint dwSignerType;
            public IntPtr psSigner;
            public uint dwError;
            public uint csCounterSigners;
            public IntPtr pasCounterSigners;
            public IntPtr pChainContext;
        }   // end: CRYPT_PROVIDER_SGNR

        // chain structures of crypt32 ( wincrypt.h ), only the first fields are read ( R11, P1 )
        [StructLayout( LayoutKind.Sequential )]
        struct CERT_TRUST_STATUS
        {
            public uint dwErrorStatus;
            public uint dwInfoStatus;
        }   // end: CERT_TRUST_STATUS

        [StructLayout( LayoutKind.Sequential )]
        struct CERT_CHAIN_CONTEXT
        {
            public uint cbSize;
            public CERT_TRUST_STATUS TrustStatus;
            public uint cChain;
            public IntPtr rgpChain;
        }   // end: CERT_CHAIN_CONTEXT

        [StructLayout( LayoutKind.Sequential )]
        struct CERT_SIMPLE_CHAIN
        {
            public uint cbSize;
            public CERT_TRUST_STATUS TrustStatus;
            public uint cElement;
            public IntPtr rgpElement;
        }   // end: CERT_SIMPLE_CHAIN

        [StructLayout( LayoutKind.Sequential )]
        struct CERT_CHAIN_ELEMENT
        {
            public uint cbSize;
            public IntPtr pCertContext;
            public CERT_TRUST_STATUS TrustStatus;
            public IntPtr pRevocationInfo;
        }   // end: CERT_CHAIN_ELEMENT

        [StructLayout( LayoutKind.Sequential )]
        struct CERT_REVOCATION_INFO
        {
            public uint cbSize;
            public uint dwRevocationResult;
        }   // end: CERT_REVOCATION_INFO

        // only the first fields are read
        [StructLayout( LayoutKind.Sequential )]
        struct CRYPT_PROVIDER_CERT
        {
            public uint cbStruct;
            public IntPtr pCert;
        }   // end: CRYPT_PROVIDER_CERT

        [StructLayout( LayoutKind.Sequential, CharSet = CharSet.Unicode )]
        struct CATALOG_INFO
        {
            public uint cbStruct;
            [MarshalAs( UnmanagedType.ByValTStr, SizeConst = 260 )]
            public string wszCatalogFile;
        }   // end: CATALOG_INFO

        [DllImport( "wintrust.dll" )]
        static extern int WinVerifyTrust( IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data );

        [DllImport( "wintrust.dll" )]
        static extern IntPtr WTHelperProvDataFromStateData( IntPtr stateData );

        [DllImport( "wintrust.dll" )]
        static extern IntPtr WTHelperGetProvSignerFromChain( IntPtr provData, uint signerIndex,
            [MarshalAs( UnmanagedType.Bool )] bool counterSigner, uint counterSignerIndex );

        [DllImport( "wintrust.dll" )]
        static extern IntPtr WTHelperGetProvCertFromChain( IntPtr signer, uint certIndex );

        [DllImport( "wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true )]
        [return: MarshalAs( UnmanagedType.Bool )]
        static extern bool CryptCATAdminAcquireContext2( out IntPtr catAdmin, IntPtr subsystem,
            string hashAlgorithm, IntPtr strongHashPolicy, uint flags );

        [DllImport( "wintrust.dll", SetLastError = true )]
        [return: MarshalAs( UnmanagedType.Bool )]
        static extern bool CryptCATAdminCalcHashFromFileHandle2( IntPtr catAdmin, SafeFileHandle file,
            ref uint hashSize, byte[ ]? hash, uint flags );

        [DllImport( "wintrust.dll", SetLastError = true )]
        static extern IntPtr CryptCATAdminEnumCatalogFromHash( IntPtr catAdmin, byte[ ] hash, uint hashSize,
            uint flags, IntPtr previousCatalog );

        [DllImport( "wintrust.dll", SetLastError = true )]
        [return: MarshalAs( UnmanagedType.Bool )]
        static extern bool CryptCATCatalogInfoFromContext( IntPtr catalog, ref CATALOG_INFO info, uint flags );

        [DllImport( "wintrust.dll" )]
        [return: MarshalAs( UnmanagedType.Bool )]
        static extern bool CryptCATAdminReleaseCatalogContext( IntPtr catAdmin, IntPtr catalog, uint flags );

        [DllImport( "wintrust.dll" )]
        [return: MarshalAs( UnmanagedType.Bool )]
        static extern bool CryptCATAdminReleaseContext( IntPtr catAdmin, uint flags );

        // a catalog file opened directly ( chapter 3f )
        const uint CRYPTCAT_OPEN_EXISTING = 0x00000002;
        static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr( -1 );

        [DllImport( "wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true )]
        static extern IntPtr CryptCATOpen( string fileName, uint openFlags, IntPtr provider, uint publicVersion, uint encodingType );

        // the member belongs to the open catalog, it is not freed on its own
        [DllImport( "wintrust.dll", CharSet = CharSet.Unicode )]
        static extern IntPtr CryptCATGetMemberInfo( IntPtr catalog, string referenceTag );

        [DllImport( "wintrust.dll" )]
        [return: MarshalAs( UnmanagedType.Bool )]
        static extern bool CryptCATClose( IntPtr catalog );

    }   // end: SignatureCheck
}   // end: namespace WindowsHelloDemo

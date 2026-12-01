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
    /// Variants of the sign-in.
    /// </summary>
    public enum SignInKind
    {
        /// <summary>nobody is signed in</summary>
        None,
        /// <summary>variant 1: Hello confirms, valid until sign-out</summary>
        Confirmation,
        /// <summary>variant 2: Hello signs a random challenge</summary>
        Key,
        /// <summary>variant 3: like 1, expires by itself</summary>
        Session
    }   // end: SignInKind

    /// <summary>
    /// Sign-in to the program with Windows Hello in three variants. No user interface of its own.
    /// Every attempt signs out first: a failed attempt never leaves an old sign-in behind.
    /// Limit: the sign-in is valid inside this program only. Whoever may change its files can get around it.
    /// created on: 01.12.26
    /// last edit: 01.12.26
    /// </summary>
    public sealed class HelloSignIn
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1.4";

        const string keyName = "Windows-Hello-Demo";

        readonly WindowsHello hello;
        readonly string file;
        SignInKind kind = SignInKind.None;
        long expiry = long.MaxValue;
        long questionEnd;

        /// <summary>
        /// Seconds left to answer the open question of any variant, 0 without a question.
        /// </summary>
        public int QuestionSeconds => Math.Max( hello.QuestionSeconds, WindowsHello.SecondsLeft( questionEnd ) );

        /// <summary>
        /// Seconds left of the session, 0 without a session.
        /// </summary>
        public int SessionSeconds => Kind == SignInKind.Session ? WindowsHello.SecondsLeft( expiry ) : 0;

        /// <summary>
        /// standard constructor
        /// </summary>
        /// <param name="hello">the question for the variants 1 and 3</param>
        /// <param name="file">place of the public key ( no secret )</param>
        public HelloSignIn( WindowsHello hello, string file )
        {
            this.hello = hello;
            this.file = file;
        }   // end: HelloSignIn

        /// <summary>
        /// Who is signed in? An expired session counts as signed out.
        /// </summary>
        public SignInKind Kind
        {
            get
            {
                if ( Environment.TickCount64 >= expiry )
                {   // session expired
                    SignOut( );
                    Expired = true;
                }   // end: session expired
                return ( kind );
            }
        }   // end: SignInKind Kind

        /// <summary>
        /// true if the last session expired by itself ( until the next sign-out or attempt ).
        /// </summary>
        public bool Expired { get; private set; }

        /// <summary>
        /// Signs out.
        /// </summary>
        public void SignOut( )
        {
            kind = SignInKind.None;
            expiry = long.MaxValue;
            Expired = false;
        }   // end: void SignOut

        /// <summary>
        /// Variant 1: confirmation.
        /// </summary>
        public async Task<HelloAnswer> Confirm( IntPtr window, CancellationToken cancel )
        {
            SignOut( );
            HelloAnswer answer = await hello.Ask( window, "Sign in to Windows-Hello-Demo", TimeSpan.FromSeconds( 60 ), cancel );
            if ( answer.Confirmed )
                kind = SignInKind.Confirmation;
            return ( answer );
        }   // end: Task Confirm

        /// <summary>
        /// Variant 3: session that expires.
        /// </summary>
        public async Task<HelloAnswer> StartSession( IntPtr window, TimeSpan duration, CancellationToken cancel )
        {
            SignOut( );
            HelloAnswer answer = await hello.Ask( window, $"Sign in for {duration.TotalSeconds:0} s", TimeSpan.FromSeconds( 60 ), cancel );
            if ( answer.Confirmed )
            {   // first the expiry, then the kind
                expiry = Environment.TickCount64 + ( long ) duration.TotalMilliseconds;
                kind = SignInKind.Session;
            }   // end: first the expiry, then the kind
            return ( answer );
        }   // end: Task StartSession

        /// <summary>
        /// Can this computer create keys with Hello?
        /// </summary>
        public async Task<bool> KeysSupported( )
        {
            return ( await KeyCredentialManager.IsSupportedAsync( ) );
        }   // end: Task KeysSupported

        /// <summary>
        /// Variant 2, setup: Hello creates a key pair; the public part goes into the file.
        /// An existing key is not replaced.
        /// </summary>
        public async Task<HelloAnswer> CreateKey( CancellationToken cancel )
        {
            SignOut( );
            return ( await Guarded( cancel, async token =>
            {
                if ( !await KeyCredentialManager.IsSupportedAsync( ) )
                    return ( new HelloAnswer( false, "keys with Hello are not possible here" ) );
                KeyCredentialRetrievalResult result = await KeyCredentialManager
                    .RequestCreateAsync( keyName, KeyCredentialCreationOption.FailIfExists ).AsTask( token );
                if ( result.Status != KeyCredentialStatus.Success )
                    return ( new HelloAnswer( false, InWords( result.Status ) ) );
                CryptographicBuffer.CopyToByteArray( result.Credential.RetrievePublicKey( ), out byte[ ] key );
                Directory.CreateDirectory( Path.GetDirectoryName( file )! );
                File.WriteAllBytes( file, key );
                return ( new HelloAnswer( true, $"key created ( public part {key.Length} bytes )" ) );
            } ) );
        }   // end: Task CreateKey

        /// <summary>
        /// Variant 2, sign-in: Hello signs a new random challenge, it is checked with the public key.
        /// </summary>
        public async Task<HelloAnswer> SignInWithKey( CancellationToken cancel )
        {
            SignOut( );
            return ( await Guarded( cancel, async token =>
            {
                if ( !File.Exists( file ) )
                    return ( new HelloAnswer( false, "no key stored, create one first" ) );
                KeyCredentialRetrievalResult result = await KeyCredentialManager.OpenAsync( keyName ).AsTask( token );
                if ( result.Status != KeyCredentialStatus.Success )
                    return ( new HelloAnswer( false, InWords( result.Status ) ) );
                byte[ ] challenge = RandomNumberGenerator.GetBytes( 32 );
                KeyCredentialOperationResult answer = await result.Credential
                    .RequestSignAsync( CryptographicBuffer.CreateFromByteArray( challenge ) ).AsTask( token );
                if ( answer.Status != KeyCredentialStatus.Success )
                    return ( new HelloAnswer( false, InWords( answer.Status ) ) );
                CryptographicBuffer.CopyToByteArray( answer.Result, out byte[ ] signature );
                if ( !SignatureValid( File.ReadAllBytes( file ), challenge, signature ) )
                    return ( new HelloAnswer( false, "the signature does not match the stored key" ) );
                kind = SignInKind.Key;
                return ( new HelloAnswer( true, "challenge signed, signature valid" ) );
            } ) );
        }   // end: Task SignInWithKey

        /// <summary>
        /// Variant 2, cleaning up: removes the key from Windows and the file.
        /// </summary>
        public async Task<HelloAnswer> DeleteKey( CancellationToken cancel )
        {
            SignOut( );
            return ( await Guarded( cancel, async token =>
            {
                bool fileExisted = File.Exists( file );
                KeyCredentialRetrievalResult result = await KeyCredentialManager.OpenAsync( keyName ).AsTask( token );
                if ( result.Status == KeyCredentialStatus.Success )
                    await KeyCredentialManager.DeleteAsync( keyName ).AsTask( token );
                else if ( result.Status != KeyCredentialStatus.NotFound )
                    return ( new HelloAnswer( false, InWords( result.Status ) ) );
                if ( fileExisted )
                    File.Delete( file );
                return ( new HelloAnswer( true, result.Status == KeyCredentialStatus.Success ? "key deleted"
                    : fileExisted ? "only the file was there, deleted" : "there was no key" ) );
            }, asks: false ) );
        }   // end: Task DeleteKey

        /// <summary>
        /// Checks a signature ( RSA, SHA-256, PKCS#1 ) with the public key.
        /// </summary>
        public static bool SignatureValid( byte[ ] key, byte[ ] challenge, byte[ ] signature )
        {
            try
            {
                using RSA rsa = RSA.Create( );
                rsa.ImportSubjectPublicKeyInfo( key, out _ );
                return ( rsa.VerifyData( challenge, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1 ) );
            }
            catch ( CryptographicException )
            {   // an unreadable key counts as invalid
                return ( false );
            }   // end: an unreadable key counts as invalid
        }   // end: bool SignatureValid

        /// <summary>
        /// One place for time limit, cancelling and errors: all of them count as not confirmed.
        /// </summary>
        async Task<HelloAnswer> Guarded( CancellationToken cancel, Func<CancellationToken, Task<HelloAnswer>> action, bool asks = true )
        {
            using CancellationTokenSource limitSource = CancellationTokenSource.CreateLinkedTokenSource( cancel );
            limitSource.CancelAfter( TimeSpan.FromSeconds( 60 ) );
            if ( asks )
                questionEnd = Environment.TickCount64 + 60000;
            try
            {
                return ( await action( limitSource.Token ) );
            }
            catch ( OperationCanceledException )
            {   // time limit or closing
                SignOut( );
                return ( new HelloAnswer( false, cancel.IsCancellationRequested ? "cancelled by the program" : "time limit reached" ) );
            }   // end: time limit or closing
            catch ( Exception error )
            {   // never let pass
                SignOut( );
                return ( new HelloAnswer( false, "error: " + error.Message ) );
            }   // end: never let pass
            finally
            {
                questionEnd = 0;
            }
        }   // end: Task Guarded

        static string InWords( KeyCredentialStatus status )
        {
            return ( status switch
            {   // status in words
                KeyCredentialStatus.NotFound => "there is no key",
                KeyCredentialStatus.UserCanceled => "cancelled",
                KeyCredentialStatus.UserPrefersPassword => "password chosen instead of Hello",
                KeyCredentialStatus.CredentialAlreadyExists => "a key already exists",
                KeyCredentialStatus.SecurityDeviceLocked => "the security device is locked",
                _ => "not successful ( " + status + " )"
            } );   // end: status in words
        }   // end: string InWords

    }   // end: HelloSignIn
}   // end: namespace WindowsHelloDemo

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

using Windows.Security.Credentials.UI;

namespace WindowsHelloDemo
{
    /// <summary>
    /// Answer to a question: only Confirmed == true lets pass, Text explains every other case.
    /// </summary>
    public sealed record HelloAnswer( bool Confirmed, string Text );

    /// <summary>
    /// Asks Windows Hello whether the signed-in user confirms. No user interface, no message boxes.
    /// Every case but 'Verified' ( cancel, time limit, error, not available ) counts as not confirmed.
    /// created on: 01.12.26
    /// last edit: 01.12.26
    /// </summary>
    public sealed class WindowsHello
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1.2";

        // only one question at a time
        readonly SemaphoreSlim gate = new SemaphoreSlim( 1, 1 );
        long questionEnd;

        /// <summary>
        /// Seconds left to answer the open question, 0 without a question.
        /// </summary>
        public int QuestionSeconds => SecondsLeft( questionEnd );

        /// <summary>
        /// Started seconds until the given tick, 0 if it is over or not set.
        /// </summary>
        internal static int SecondsLeft( long end )
        {
            return ( end == 0 ? 0 : ( int ) Math.Max( 0, ( end - Environment.TickCount64 + 999 ) / 1000 ) );
        }   // end: int SecondsLeft

        /// <summary>
        /// Reads whether Windows Hello can be used on this computer.
        /// </summary>
        public async Task<HelloAnswer> Available( )
        {
            UserConsentVerifierAvailability state = await UserConsentVerifier.CheckAvailabilityAsync( );
            return ( new HelloAnswer( state == UserConsentVerifierAvailability.Available, state switch
            {   // state in words
                UserConsentVerifierAvailability.Available => "available",
                UserConsentVerifierAvailability.DeviceNotPresent => "no device present",
                UserConsentVerifierAvailability.NotConfiguredForUser => "not set up for this account",
                UserConsentVerifierAvailability.DisabledByPolicy => "disabled by policy",
                UserConsentVerifierAvailability.DeviceBusy => "device is busy",
                _ => "unknown ( " + ( int ) state + " )"
            } ) );   // end: state in words
        }   // end: Task Available

        /// <summary>
        /// Asks Windows Hello.
        /// </summary>
        /// <param name="window">handle of the window the question belongs to</param>
        /// <param name="reason">shown in the question: what is confirmed</param>
        /// <param name="limit">afterwards the question counts as not confirmed</param>
        /// <param name="cancel">cancels the question, e.g. when closing</param>
        public async Task<HelloAnswer> Ask( IntPtr window, string reason, TimeSpan limit, CancellationToken cancel = default )
        {
            if ( !await gate.WaitAsync( 0, CancellationToken.None ) )
                return ( new HelloAnswer( false, "another question is still open" ) );
            using CancellationTokenSource limitSource = CancellationTokenSource.CreateLinkedTokenSource( cancel );
            try
            {
                limitSource.CancelAfter( limit );
                questionEnd = Environment.TickCount64 + ( long ) limit.TotalMilliseconds;
                UserConsentVerificationResult result = await UserConsentVerifierInterop
                    .RequestVerificationForWindowAsync( window, reason ).AsTask( limitSource.Token );
                return ( new HelloAnswer( result == UserConsentVerificationResult.Verified, result switch
                {   // result in words
                    UserConsentVerificationResult.Verified => "confirmed",
                    UserConsentVerificationResult.DeviceNotPresent => "no device present",
                    UserConsentVerificationResult.NotConfiguredForUser => "not set up for this account",
                    UserConsentVerificationResult.DisabledByPolicy => "disabled by policy",
                    UserConsentVerificationResult.DeviceBusy => "device is busy",
                    UserConsentVerificationResult.RetriesExhausted => "too many failed attempts",
                    UserConsentVerificationResult.Canceled => "cancelled",
                    _ => "unknown ( " + ( int ) result + " )"
                } ) );   // end: result in words
            }
            catch ( OperationCanceledException )
            {   // time limit or closing
                return ( new HelloAnswer( false, cancel.IsCancellationRequested ? "cancelled by the program" : "time limit reached" ) );
            }   // end: time limit or closing
            catch ( Exception error )
            {   // never let pass
                return ( new HelloAnswer( false, "error: " + error.Message ) );
            }   // end: never let pass
            finally
            {
                questionEnd = 0;
                gate.Release( );
            }
        }   // end: Task Ask

    }   // end: WindowsHello
}   // end: namespace WindowsHelloDemo

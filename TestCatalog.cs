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
using System.Text;

namespace WindowsHelloDemo
{
    /// <summary>
    /// What building, signing and checking the catalog found. CertificateCreated and Thumbprint name the test certificate
    /// of chapter 3c, as SigningReport does ( null: not reached ).
    /// </summary>
    public sealed record CatalogReport( string? Catalog, string MakeCatText, string SignToolText,
        SignatureResult? CatalogSignature, List<( string Name, SignatureResult Result )> Members, string Text,
        bool CertificateCreated = false, string? Thumbprint = null );

    /// <summary>
    /// Chapter 3f: a catalog for this program. A catalog ( .cat ) is a signed list of hashes; the files in it carry no
    /// signature themselves. makecat from the Windows SDK builds it from a definition ( .cdf, SHA256 ) over the program file
    /// and its DLL, signtool signs it with the test certificate of chapter 3c ( no time stamp ), then every file is checked
    /// against exactly this catalog. The catalog is not installed in Windows ( that needs administrator rights ).
    /// Windows does not trust the test certificate: a listed file must say "not trusted", a changed copy and a file that is
    /// not in it "not listed". No administrator rights, no user interface, no message boxes.
    /// created on: 04.12.26
    /// last edit: 08.12.26
    /// </summary>
    public static class TestCatalog
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.3.1";

        /// <summary>folder of the catalog</summary>
        public static string CatalogFolder => Path.Combine( Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData ), "Windows-Hello-Demo", "catalog" );

        /// <summary>name of the catalog file</summary>
        public const string CatalogName = "Windows-Hello-Demo.cat";

        /// <summary>
        /// Builds the catalog over the program and its DLL, signs it with the test certificate ( created if missing ) and
        /// checks every file against it, a copy with one changed byte and a file that is not in it. Never throws.
        /// </summary>
        /// <param name="program">program file, e.g. this program</param>
        public static CatalogReport BuildAndCheck( string program )
        {
            string? catalog = null;
            string makeText = "not started";
            string signText = "not started";
            SignatureResult? catalogSignature = null;
            bool created = false;
            string? thumbprint = null;
            List<( string, SignatureResult )> members = new List<( string, SignatureResult )>( );
            List<string> notes = new List<string>( );
            List<string> copies = new List<string>( );
            string? changed = null;
            try
            {
                List<string> files = new List<string> { program };
                string library = Path.ChangeExtension( program, ".dll" );
                if ( File.Exists( library ) )
                    files.Add( library );

                Directory.CreateDirectory( CatalogFolder );
                string definition = Path.Combine( CatalogFolder, "Windows-Hello-Demo.cdf" );
                catalog = Path.Combine( CatalogFolder, CatalogName );
                File.Delete( catalog );     // makecat leaves a catalog behind even when it fails ( measured 04.12.26 )

                // makecat drops every letter outside ASCII from the definition ( "Prüf" -> "Prf", measured 04.12.26 ):
                // the files go in as copies with ASCII names, makecat runs in the catalog folder, the definition has no paths.
                // The catalog stores hashes, so it is valid for the originals as well.
                foreach ( string file in files )
                {   // copy with an ASCII name
                    string copy = Path.Combine( CatalogFolder, $"member{copies.Count + 1}" + Path.GetExtension( file ) );
                    File.Copy( file, copy, true );
                    copies.Add( copy );
                }   // end: copy with an ASCII name
                WriteDefinition( definition, copies.Select( Path.GetFileName ).OfType<string>( ) );

                SignToolAnswer make = SignatureCheck.RunTool( new[ ] { "-v", definition }, 30, "Succeeded", "makecat.exe", CatalogFolder );
                foreach ( string copy in copies )
                    File.Delete( copy );
                makeText = make.Text;
                if ( !make.Started || make.ExitCode != 0 || !File.Exists( catalog ) )
                {   // nothing to sign
                    notes.Add( "no catalog built" );
                    return ( new CatalogReport( null, makeText, signText, null, members, string.Join( "; ", notes ) ) );
                }   // end: nothing to sign

                thumbprint = TestSigning.Thumbprint( out created );
                ( bool ok, string text ) = TestSigning.RunSign( catalog, thumbprint );
                signText = text;
                if ( !ok )
                    notes.Add( "catalog not signed" );
                catalogSignature = SignatureCheck.Check( catalog );

                foreach ( string file in files )
                    members.Add( ( Path.GetFileName( file ), SignatureCheck.CheckInCatalog( file, catalog ) ) );

                changed = Path.Combine( CatalogFolder, Path.GetFileNameWithoutExtension( program ) + "-changed" + Path.GetExtension( program ) );
                File.Copy( program, changed, true );
                TestSigning.ChangeOneByte( changed );
                members.Add( ( Path.GetFileName( program ) + " with one changed byte", SignatureCheck.CheckInCatalog( changed, catalog ) ) );
                File.Delete( changed );

                members.Add( ( Path.GetFileName( definition ) + " ( not in the catalog )", SignatureCheck.CheckInCatalog( definition, catalog ) ) );
            }
            catch ( Exception error )
            {   // the demo goes on
                notes.Add( "error: " + error.Message );
            }   // end: the demo goes on
            foreach ( string rest in copies.Append( changed ).OfType<string>( ) )
            {   // copies an error left behind
                try
                {
                    if ( File.Exists( rest ) )
                        File.Delete( rest );
                }
                catch ( Exception error ) when ( error is IOException || error is UnauthorizedAccessException )
                {   // in use: it stays, the menu item 'delete' removes it later ( the reason is the error before )
                    notes.Add( "stays: " + Path.GetFileName( rest ) );
                }   // end: in use: it stays
            }   // end: copies an error left behind
            return ( new CatalogReport( catalog, makeText, signText, catalogSignature, members,
                notes.Count == 0 ? "ok" : string.Join( "; ", notes ), created, thumbprint ) );

        }   // end: CatalogReport BuildAndCheck

        /// <summary>
        /// The report as lines for the display.
        /// </summary>
        public static IEnumerable<string> Describe( CatalogReport report )
        {
            yield return ( "makecat: " + report.MakeCatText );
            if ( report.Thumbprint != null )
                yield return ( $"Test certificate '{TestSigning.Subject}' in CurrentUser\\My, {( report.CertificateCreated ? "created now" : "already there" )}, thumbprint {report.Thumbprint}." );
            yield return ( "signtool sign: " + report.SignToolText );
            if ( report.Catalog != null && report.CatalogSignature != null )
                yield return ( SignatureCheck.Describe( report.Catalog, report.CatalogSignature ) );
            foreach ( ( string name, SignatureResult result ) in report.Members )
            {   // each file against this catalog
                string text = $"'{name}' in this catalog: {result.Text}";
                if ( result.Signer != null )
                    text += $". Catalog signed by {result.Signer}, issued by {result.Issuer}";
                yield return ( text + "." );
            }   // end: each file against this catalog
            if ( report.Text != "ok" )
                yield return ( report.Text + "." );

        }   // end: IEnumerable<string> Describe

        /// <summary>
        /// Removes the catalog folder. A file that is in use stays and is named. Never throws.
        /// </summary>
        /// <returns>number of files removed and a note</returns>
        public static ( int removed, string note ) Delete( )
        {
            int removed = 0;
            List<string> notes = new List<string>( );
            try
            {
                if ( !Directory.Exists( CatalogFolder ) )
                    return ( 0, "ok" );
                foreach ( string file in Directory.GetFiles( CatalogFolder ) )
                {   // each file
                    try
                    {
                        File.Delete( file );
                        removed++;
                    }
                    catch ( Exception error ) when ( error is IOException || error is UnauthorizedAccessException )
                    {   // in use: it stays
                        notes.Add( "stays: " + Path.GetFileName( file ) + " ( " + error.Message + " )" );
                    }   // end: in use: it stays
                }   // end: each file
                if ( notes.Count == 0 )
                    Directory.Delete( CatalogFolder );
            }
            catch ( Exception error )
            {   // say it
                notes.Add( "error: " + error.Message );
            }   // end: say it
            return ( removed, notes.Count == 0 ? "ok" : string.Join( "; ", notes ) );

        }   // end: Delete

        /// <summary>
        /// catalog definition for makecat: SHA256, one hash entry per file, names relative to the catalog folder, only ASCII
        /// ( makecat reads no UTF-8 or UTF-16 and drops other letters; without ResultDir the catalog goes to its working folder )
        /// </summary>
        static void WriteDefinition( string definition, IEnumerable<string> names )
        {
            StringBuilder text = new StringBuilder( );
            text.AppendLine( "[CatalogHeader]" );
            text.AppendLine( "Name=" + CatalogName );
            text.AppendLine( "PublicVersion=0x0000001" );
            text.AppendLine( "EncodingType=0x00010001" );
            text.AppendLine( "CatalogVersion=2" );
            text.AppendLine( "HashAlgorithms=SHA256" );
            text.AppendLine( );
            text.AppendLine( "[CatalogFiles]" );
            int number = 0;
            foreach ( string name in names )
                text.AppendLine( $"<HASH>file{++number}=" + name );
            File.WriteAllText( definition, text.ToString( ), Encoding.ASCII );

        }   // end: void WriteDefinition

    }   // end: TestCatalog
}   // end: namespace WindowsHelloDemo

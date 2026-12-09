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
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using System.Xml.Linq;

namespace WindowsHelloDemo
{
    /// <summary>
    /// one file of the block map as checked: its name and size in the block map, how many blocks it has there, the blocks
    /// whose hash does not match, whether it is missing in the package, how many bytes were read and why it could not be read
    /// </summary>
    public sealed record PackageFile( string Name, long Size, int Blocks, IReadOnlyList<int> BadBlocks, bool Missing, long ReadSize, string Error );

    /// <summary>
    /// the signer of a package as written in AppxSignature.p7x: subject, how long the certificate is valid, thumbprint
    /// </summary>
    public sealed record PackageSigner( string Subject, DateTime From, DateTime To, string Thumbprint );

    /// <summary>
    /// what a package says about itself ( AppxManifest.xml ), how its content was checked ( AppxBlockMap.xml ) and who signed it
    /// </summary>
    public sealed record PackageContent( string File, string Name, string Publisher, string Version, string Architecture,
        string DisplayName, string Executable, IReadOnlyList<string> Capabilities, string HashMethod, bool HashChecked,
        IReadOnlyList<PackageFile> Files, IReadOnlyList<string> NotInBlockMap, PackageSigner? Signer, string SignerProblem );

    /// <summary>
    /// Chapter 8: checks an app package ( .msix or .appx, made with makeappx of the Windows SDK ) without installing it and
    /// without any tool: a package is a ZIP file; AppxManifest.xml says who made it and which rights it asks for,
    /// AppxBlockMap.xml holds a SHA-256 hash for every block of 64 KB of every file, AppxSignature.p7x the signature.
    /// The class reads the manifest, computes every block again and compares it with the block map, and names the signer.
    /// Whether the signature fits the content is not checked here ( Windows does it when installing, or signtool verify ).
    /// Measured before ( 09.12.26, LAPTOP25, makeappx 10.0.26100.7705, journal Kapitel 8 ): the hashes are SHA-256 over the
    /// unpacked blocks ( 505 of 505 in a package of this demo ); one byte changed gave exactly that file and block, and
    /// makeappx unpack refused the package; names with a space stand in the ZIP as "read%20me.txt", in the block map as
    /// "read me.txt"; signing adds AppxSignature.p7x and AppxMetadata\CodeIntegrity.cat, both not in the block map. The ZIP
    /// has a checksum of its own ( CRC32 ), and .NET checks it at the end of each file and then gives out nothing of that
    /// read: a byte changed directly in a small file stored without packing ( the logos ) is reported by the ZIP, a file
    /// packed again by a program ( with a new CRC32 ) only by the block map.
    /// created on: 09.12.26
    /// last edit: 09.12.26
    /// </summary>
    public static class PackageCheck
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1";

        /// <summary>size of one block in the block map</summary>
        public const int BlockSize = 65536;

        /// <summary>the hash method of the block map that is checked</summary>
        public const string Sha256 = "http://www.w3.org/2001/04/xmlenc#sha256";

        /// <summary>largest manifest, block map or signature that is read ( the measured ones had less than 40 KB )</summary>
        public const long MaxPartBytes = 10L * 1024 * 1024;

        /// <summary>the files of the package itself: they are not in the block map</summary>
        static readonly string[ ] ownFiles = { "AppxBlockMap.xml", "AppxSignature.p7x", "[Content_Types].xml", @"AppxMetadata\CodeIntegrity.cat" };

        /// <summary>a few rights explained in words</summary>
        static readonly Dictionary<string, string> rights = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
        {
            { "runFullTrust", "runs as a normal desktop program, with all rights of the user" },
            { "internetClient", "may connect to the internet" },
            { "internetClientServer", "may connect to the internet and accept connections from it" },
            { "privateNetworkClientServer", "may connect within the home or work network and accept connections there" }
        };

        /// <summary>
        /// reads the package and checks every block; throws InvalidDataException with the reason when the file is not one
        /// package ( not a ZIP, no block map or manifest, a bundle )
        /// </summary>
        public static PackageContent Read( string file )
        {
            FileInfo info = new FileInfo( file );
            if ( !info.Exists )
                throw new FileNotFoundException( $"'{file}' does not exist.", file );
            if ( info.Length == 0 )
                throw new InvalidDataException( $"'{file}' is not a package: the file is empty." );
            using FileStream stream = new FileStream( file, FileMode.Open, FileAccess.Read, FileShare.Read );
            ZipArchive zip;
            try
            {
                zip = new ZipArchive( stream, ZipArchiveMode.Read );
            }
            catch ( InvalidDataException error )
            {   // not a ZIP
                throw new InvalidDataException( $"'{file}' is not a package: it is not a ZIP file ( {error.Message.TrimEnd( '.' )} ).", error );
            }   // end: not a ZIP
            using ( zip )
            {   // the parts by their real name
                Dictionary<string, ZipArchiveEntry> entries = new Dictionary<string, ZipArchiveEntry>( StringComparer.OrdinalIgnoreCase );
                foreach ( ZipArchiveEntry entry in zip.Entries )
                {   // names in the ZIP are written like an address ( "read%20me.txt" ), in the block map as they are
                    if ( entry.FullName.EndsWith( "/" ) )
                        continue;
                    string name = Uri.UnescapeDataString( entry.FullName ).Replace( '/', '\\' );
                    if ( entries.ContainsKey( name ) )
                        throw new InvalidDataException( $"'{file}' is not a valid package: '{name}' is in it twice." );
                    entries[ name ] = entry;
                }   // end: names in the ZIP
                if ( entries.ContainsKey( @"AppxMetadata\AppxBundleManifest.xml" ) )
                    throw new InvalidDataException( $"'{file}' is a bundle of packages, not one package; unpack it with 'makeappx unbundle' and check the packages in it." );
                if ( !entries.TryGetValue( "AppxBlockMap.xml", out ZipArchiveEntry? mapEntry ) )
                    throw new InvalidDataException( $"'{file}' is not a package: there is no AppxBlockMap.xml in it." );
                if ( !entries.TryGetValue( "AppxManifest.xml", out ZipArchiveEntry? manifestEntry ) )
                    throw new InvalidDataException( $"'{file}' is not a package: there is no AppxManifest.xml in it." );
                XElement map = LoadXml( mapEntry, file, "AppxBlockMap.xml", "BlockMap" );
                XElement manifest = LoadXml( manifestEntry, file, "AppxManifest.xml", "Package" );

                string method = ( string? )map.Attribute( "HashMethod" ) ?? "";
                bool check = method == Sha256;
                List<PackageFile> files = new List<PackageFile>( );
                HashSet<string> listed = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
                foreach ( XElement element in map.Elements( ).Where( e => e.Name.LocalName == "File" ) )
                {   // one file of the block map
                    string name = ( string? )element.Attribute( "Name" ) ?? "";
                    long size = long.TryParse( ( string? )element.Attribute( "Size" ), out long s ) ? s : -1;
                    string[ ] hashes = element.Elements( ).Where( e => e.Name.LocalName == "Block" )
                        .Select( e => ( string? )e.Attribute( "Hash" ) ?? "" ).ToArray( );
                    listed.Add( name );
                    if ( !entries.TryGetValue( name, out ZipArchiveEntry? entry ) )
                        files.Add( new PackageFile( name, size, hashes.Length, Array.Empty<int>( ), true, 0, "" ) );
                    else if ( check )
                        files.Add( CheckFile( entry, name, size, hashes ) );
                    else
                        files.Add( new PackageFile( name, size, hashes.Length, Array.Empty<int>( ), false, size, "" ) );
                }   // end: one file of the block map
                List<string> notListed = entries.Keys.Where( k => !listed.Contains( k ) && !ownFiles.Contains( k, StringComparer.OrdinalIgnoreCase ) )
                    .OrderBy( k => k, StringComparer.OrdinalIgnoreCase ).ToList( );

                XElement? identity = manifest.Elements( ).FirstOrDefault( e => e.Name.LocalName == "Identity" );
                string displayName = manifest.Elements( ).Where( e => e.Name.LocalName == "Properties" ).Elements( )
                    .FirstOrDefault( e => e.Name.LocalName == "DisplayName" )?.Value.Trim( ) ?? "";
                string executable = string.Join( ", ", manifest.Elements( ).Where( e => e.Name.LocalName == "Applications" ).Elements( )
                    .Where( e => e.Name.LocalName == "Application" ).Select( e => ( string? )e.Attribute( "Executable" ) ?? "" ).Where( x => x.Length > 0 ) );
                List<string> capabilities = manifest.Elements( ).Where( e => e.Name.LocalName == "Capabilities" ).Elements( )
                    .Select( e => ( string? )e.Attribute( "Name" ) ?? "" ).Where( x => x.Length > 0 ).ToList( );
                ( PackageSigner? signer, string signerProblem ) = ReadSigner( entries );

                return ( new PackageContent( file, Attribute( identity, "Name" ), Attribute( identity, "Publisher" ), Attribute( identity, "Version" ),
                    Attribute( identity, "ProcessorArchitecture" ), displayName, executable, capabilities, method, check, files, notListed,
                    signer, signerProblem ) );
            }   // end: the parts by their real name

        }   // end: PackageContent Read

        /// <summary>
        /// the package in words: who, rights, signature, content, and every block that does not match
        /// </summary>
        public static List<string> Describe( PackageContent package )
        {
            List<string> text = new List<string>( );
            text.Add( $"Package {Path.GetFileName( package.File )}:" );
            text.Add( $"  who: {Show( package.Name )}, version {Show( package.Version )}, {Show( package.Architecture )}, published by {Show( package.Publisher )}." );
            text.Add( $"  shown as: {Show( package.DisplayName )}; starts: {( package.Executable.Length == 0 ? "no program ( no application in the manifest )" : package.Executable )}." );
            if ( package.Capabilities.Count == 0 )
                text.Add( "  rights: none asked for." );
            else
            {   // each right in words
                text.Add( "  rights:" );
                foreach ( string capability in package.Capabilities )
                    text.Add( $"    {capability}: {( rights.TryGetValue( capability, out string? words ) ? words : "not explained here" )}" );
            }   // end: each right in words
            if ( package.Signer != null )
            {   // signed
                text.Add( $"  signature: signed by {package.Signer.Subject}, certificate valid from {package.Signer.From:dd.MM.yyyy} to {package.Signer.To:dd.MM.yyyy} ( thumbprint {package.Signer.Thumbprint} )." );
                text.Add( "  whether the signature fits the content is not checked here: Windows checks it when installing, or 'signtool verify /pa <package>'." );
            }   // end: signed
            else if ( package.SignerProblem.Length > 0 )
                text.Add( "  signature: " + package.SignerProblem );
            else
                text.Add( "  signature: not signed ( no AppxSignature.p7x ); Windows installs only signed packages." );

            int blocks = package.Files.Sum( f => f.Blocks );
            text.Add( $"  content: {Count( package.Files.Count, "file" )} in the block map, {Count( blocks, "block" )} of up to 64 KB, hash {Show( package.HashMethod )}." );
            if ( !package.HashChecked )
            {   // other method
                text.Add( "Result: the hash method is not SHA-256, the blocks are not checked." );
                return ( text );
            }   // end: other method

            List<string> problems = new List<string>( );
            foreach ( PackageFile file in package.Files )
            {   // what does not fit
                if ( file.Missing )
                    problems.Add( $"  {file.Name}: in the block map, but not in the package." );
                else if ( file.Error.Length > 0 )
                {   // the ZIP stopped: with the blocks found until then
                    problems.Add( file.BadBlocks.Count > 0
                        ? $"  {file.Name}: {BadBlocks( file )}; the ZIP reports too: {file.Error}."
                        : $"  {file.Name}: could not be read ( {file.Error} )." );
                }   // end: the ZIP stopped
                else
                {   // blocks and size
                    if ( file.BadBlocks.Count > 0 )
                        problems.Add( $"  {file.Name}: {BadBlocks( file )}." );
                    if ( file.ReadSize > file.Size )
                        problems.Add( $"  {file.Name}: longer than the block map says ( {file.Size:N0} bytes ); reading stopped there." );
                    else if ( file.ReadSize < file.Size )
                        problems.Add( $"  {file.Name}: {file.ReadSize:N0} bytes, the block map says {file.Size:N0}." );
                }   // end: blocks and size
            }   // end: what does not fit
            foreach ( string name in package.NotInBlockMap )
                problems.Add( $"  {name}: in the package, but not in the block map." );

            if ( problems.Count > 0 )
            {   // changed or damaged
                text.AddRange( problems );
                text.Add( $"Result: {Count( problems.Count, "problem" )}; the content is not as it was packed ( changed afterwards, or damaged )." );
            }   // end: changed or damaged
            else
                text.Add( $"Result: {( blocks == 1 ? "the 1 block matches" : $"all {blocks} blocks match" )}; the content is as it was packed." );
            return ( text );

        }   // end: List<string> Describe

        /// <summary>
        /// reads one file of the package block by block and compares each block with its hash; reading stops when the file is
        /// longer than the block map says
        /// </summary>
        static PackageFile CheckFile( ZipArchiveEntry entry, string name, long size, string[ ] hashes )
        {
            List<int> bad = new List<int>( );
            byte[ ] buffer = new byte[ BlockSize ];
            long read = 0;
            int block = 0;
            string error = "";
            try
            {
                using Stream stream = entry.Open( );
                while ( read <= size && error.Length == 0 )
                {   // one block; the block read before a damage of the ZIP is still checked
                    ( int length, string problem ) = ReadBlock( stream, buffer );
                    error = problem;
                    if ( length == 0 )
                        break;
                    if ( block < hashes.Length && Convert.ToBase64String( SHA256.HashData( buffer.AsSpan( 0, length ) ) ) != hashes[ block ] )
                        bad.Add( block );
                    read += length;
                    block++;
                }   // end: one block
            }
            catch ( InvalidDataException damage )
            {   // the entry cannot even be opened ( for example an unknown way of packing )
                error = damage.Message.TrimEnd( '.' );
            }   // end: the entry cannot even be opened
            return ( new PackageFile( name, size, hashes.Length, bad, false, read, error ) );

        }   // end: PackageFile CheckFile

        /// <summary>
        /// fills the buffer as far as the stream goes: the number of bytes read, and what the ZIP reported when it stopped
        /// ( .NET checks the CRC32 of the ZIP at the end of an entry, measured 09.12.26 )
        /// </summary>
        static ( int, string ) ReadBlock( Stream stream, byte[ ] buffer )
        {
            int filled = 0;
            try
            {
                while ( filled < buffer.Length )
                {   // a stream may give less than asked for
                    int n = stream.Read( buffer, filled, buffer.Length - filled );
                    if ( n == 0 )
                        break;
                    filled += n;
                }   // end: a stream may give less
            }
            catch ( InvalidDataException damage )
            {   // the ZIP itself is damaged
                return ( filled, damage.Message.TrimEnd( '.' ) );
            }   // end: the ZIP itself is damaged
            return ( filled, "" );

        }   // end: ( int, string ) ReadBlock

        /// <summary>
        /// the signer from AppxSignature.p7x ( "PKCX" and a PKCS #7 signature ); null without the file, then or with a
        /// problem the second value says why
        /// </summary>
        static ( PackageSigner?, string ) ReadSigner( Dictionary<string, ZipArchiveEntry> entries )
        {
            if ( !entries.TryGetValue( "AppxSignature.p7x", out ZipArchiveEntry? entry ) )
                return ( null, "" );
            if ( entry.Length > MaxPartBytes )
                return ( null, $"AppxSignature.p7x is not read: {entry.Length:N0} bytes." );
            byte[ ] data;
            try
            {
                using Stream stream = entry.Open( );
                using MemoryStream copy = new MemoryStream( );
                stream.CopyTo( copy );
                data = copy.ToArray( );
            }
            catch ( InvalidDataException error )
            {   // damaged in the ZIP
                return ( null, "AppxSignature.p7x could not be read ( " + error.Message.TrimEnd( '.' ) + " )." );
            }   // end: damaged in the ZIP
            if ( data.Length < 4 || data[ 0 ] != ( byte )'P' || data[ 1 ] != ( byte )'K' || data[ 2 ] != ( byte )'C' || data[ 3 ] != ( byte )'X' )
                return ( null, "AppxSignature.p7x does not start with PKCX, so it is no signature of a package." );
            try
            {
                SignedCms signature = new SignedCms( );
                signature.Decode( data.AsSpan( 4 ) );
                X509Certificate2? certificate = signature.SignerInfos.Count > 0 ? signature.SignerInfos[ 0 ].Certificate : null;
                if ( certificate == null )
                    return ( null, "AppxSignature.p7x holds no certificate of the signer." );
                return ( new PackageSigner( certificate.Subject, certificate.NotBefore, certificate.NotAfter, certificate.Thumbprint ), "" );
            }
            catch ( CryptographicException error )
            {   // not PKCS #7
                return ( null, "AppxSignature.p7x could not be read ( " + error.Message.TrimEnd( '.' ) + " )." );
            }   // end: not PKCS #7

        }   // end: ( PackageSigner?, string ) ReadSigner

        /// <summary>
        /// reads a part of the package as XML without a DTD; its root must have the expected name ( namespaces vary )
        /// </summary>
        static XElement LoadXml( ZipArchiveEntry entry, string file, string part, string root )
        {
            if ( entry.Length > MaxPartBytes )
                throw new InvalidDataException( $"'{file}': {part} is not read, {entry.Length:N0} bytes." );
            XmlReaderSettings settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreProcessingInstructions = true,
                IgnoreComments = true
            };
            XDocument document;
            try
            {
                using Stream stream = entry.Open( );
                using XmlReader reader = XmlReader.Create( stream, settings );
                document = XDocument.Load( reader );
            }
            catch ( XmlException error )
            {   // not XML, or a DTD
                throw new InvalidDataException( $"'{file}' is not a valid package: {part} is not readable ( {error.Message} )", error );
            }   // end: not XML
            if ( document.Root == null || document.Root.Name.LocalName != root )
                throw new InvalidDataException( $"'{file}' is not a valid package: the root of {part} is not {root} ( root: {document.Root?.Name.LocalName} )." );
            return ( document.Root );

        }   // end: XElement LoadXml

        /// <summary>
        /// "1 block does not match ( block 0, counted from 0 )", "2 blocks do not match ( blocks 0, 2, … )"
        /// </summary>
        static string BadBlocks( PackageFile file )
        {
            bool one = file.BadBlocks.Count == 1;
            return ( $"{Count( file.BadBlocks.Count, "block" )} {( one ? "does" : "do" )} not match ( {( one ? "block" : "blocks" )} {string.Join( ", ", file.BadBlocks )}, counted from 0 )" );

        }   // end: string BadBlocks

        /// <summary>
        /// an attribute of the element as text, empty when missing
        /// </summary>
        static string Attribute( XElement? element, string name )
        {
            return ( ( string? )element?.Attribute( name ) ?? "" );

        }   // end: string Attribute

        /// <summary>
        /// a number with its word, "1 block", "2 blocks"
        /// </summary>
        static string Count( int number, string word )
        {
            return ( $"{number} {word}{( number == 1 ? "" : "s" )}" );

        }   // end: string Count

        /// <summary>
        /// a value for the text, "none" when empty
        /// </summary>
        static string Show( string value )
        {
            return ( value.Length == 0 ? "none" : value );

        }   // end: string Show

    }   // end: PackageCheck

}   // end: namespace WindowsHelloDemo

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

using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WindowsHelloDemo
{
    /// <summary>
    /// one manifest as stored in a program file: its resource number ( or name ), its bytes exactly as stored, and whether
    /// Windows itself accepts it ( null when not asked, for a manifest without a file ) with the reason when it does not
    /// </summary>
    public sealed record ManifestResource( string Name, byte[ ] Bytes, bool? Accepted = null, string WindowsReason = "" );

    /// <summary>
    /// all manifests of a program file ( none when it has no manifest )
    /// </summary>
    public sealed record ManifestContent( string File, IReadOnlyList<ManifestResource> Manifests );

    /// <summary>
    /// Chapter 9: reads the manifests embedded in a program file ( .exe or .dll ) and explains them in words; the same
    /// as 'mt -inputresource:&lt;file&gt;;#1 -out:&lt;file&gt;' of the Windows SDK, but without any tool. A manifest is a
    /// resource of type 24 ( RT_MANIFEST ) in the file: number 1 for a program, 2 for a DLL, 3 for a DLL that is not
    /// loaded by the system loader. The file is loaded as data only ( LoadLibraryEx with LOAD_LIBRARY_AS_DATAFILE and
    /// LOAD_LIBRARY_AS_IMAGE_RESOURCE ): no code of it runs.
    /// Whether Windows itself accepts a manifest is asked with CreateActCtx, the function the loader uses for it: it reads
    /// the manifest from the file and resolves what it needs on this computer ( a "no" can also mean that something it asks
    /// for is missing here ), without starting anything and without rights. Meant for 64-bit programs, like the demo itself.
    /// Measured before ( 10.12.26, LAPTOP25, mt 10.0.26100.7705, journal Kapitel 9 ): mt does not give out the bytes as
    /// stored, it writes them anew ( UTF-8 with BOM, empty elements written out ); a .NET program without a manifest of
    /// its own carries the one of the SDK ( name MyApplication.app, asInvoker ); kernel32.dll has none ( mt: exit 31 ).
    /// changepk.exe of Windows uses the prefix asmv3 without declaring it: mt refuses to read it ( exit 31 ); such a manifest
    /// is read here with the prefix given, and the line "note:" names it.
    /// created on: 10.12.26
    /// last edit: 10.12.26
    /// </summary>
    public static class ManifestReader
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1.2";

        /// <summary>the resource type of a manifest</summary>
        const int RtManifest = 24;

        /// <summary>largest manifest that is shown ( the measured ones had less than 2 KB )</summary>
        public const int MaxBytes = 1024 * 1024;

        const uint LoadAsDatafile = 0x00000002;
        const uint LoadAsImageResource = 0x00000020;
        const int ErrorResourceTypeNotFound = 1813;
        const int ErrorResourceDataNotFound = 1812;
        const uint ActCtxResourceNameValid = 0x00000008;

        /// <summary>the Windows versions a program may name as supported ( compatibility section of the manifest )</summary>
        static readonly Dictionary<string, string> systems = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
        {
            { "{e2011457-1546-43c5-a5fe-008deee3d3f0}", "Windows Vista" },
            { "{35138b9a-5d96-4fbd-8e2d-a2440225f93a}", "Windows 7" },
            { "{4a2f28e3-53b9-4441-ba9c-d69d4a4a6e38}", "Windows 8" },
            { "{1f676c76-80e1-4239-95bb-83d0f6d0da78}", "Windows 8.1" },
            { "{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}", "Windows 10 and 11" }
        };

        /// <summary>the execution levels in words</summary>
        static readonly Dictionary<string, string> levels = new Dictionary<string, string>( StringComparer.Ordinal )
        {
            { "asInvoker", "runs with the rights of the user who starts it, no UAC question" },
            { "highestAvailable", "asks for the highest rights the user has: an administrator gets the UAC question, other users start it normally" },
            { "requireAdministrator", "needs administrator rights: the UAC question comes every time, a user without them cannot start it" }
        };

        /// <summary>the DPI values in words</summary>
        static readonly Dictionary<string, string> dpiWords = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
        {
            { "PerMonitorV2", "scales itself on every monitor ( version 2, from Windows 10 1703 )" },
            { "PerMonitor", "scales itself on every monitor" },
            { "true/pm", "scales itself on every monitor" },
            { "per monitor", "scales itself on every monitor" },
            { "System", "scales once for the whole system; Windows stretches it on other monitors" },
            { "true", "scales once for the whole system; Windows stretches it on other monitors" },
            { "Unaware", "does not scale itself: Windows stretches it ( it may look blurred )" },
            { "false", "does not scale itself: Windows stretches it ( it may look blurred )" },
            { "GdiScaled", "Windows scales its GDI drawing" }
        };

        [DllImport( "kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode )]
        static extern IntPtr LoadLibraryExW( string fileName, IntPtr file, uint flags );

        [DllImport( "kernel32.dll", SetLastError = true )]
        static extern bool FreeLibrary( IntPtr module );

        [DllImport( "kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode )]
        static extern bool EnumResourceNamesW( IntPtr module, IntPtr type, EnumNames callback, IntPtr parameter );

        [DllImport( "kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode )]
        static extern IntPtr FindResourceW( IntPtr module, IntPtr name, IntPtr type );

        [DllImport( "kernel32.dll", SetLastError = true )]
        static extern uint SizeofResource( IntPtr module, IntPtr resource );

        [DllImport( "kernel32.dll", SetLastError = true )]
        static extern IntPtr LoadResource( IntPtr module, IntPtr resource );

        [DllImport( "kernel32.dll", SetLastError = true )]
        static extern IntPtr LockResource( IntPtr data );

        delegate bool EnumNames( IntPtr module, IntPtr type, IntPtr name, IntPtr parameter );

        /// <summary>ACTCTXW: which file and which resource the activation context is made from</summary>
        [StructLayout( LayoutKind.Sequential, CharSet = CharSet.Unicode )]
        struct ActCtx
        {
            public int Size;
            public uint Flags;
            public string Source;
            public ushort ProcessorArchitecture;
            public ushort LangId;
            public string? AssemblyDirectory;
            public IntPtr ResourceName;
            public string? ApplicationName;
            public IntPtr Module;
        }   // end: ActCtx

        [DllImport( "kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode )]
        static extern IntPtr CreateActCtxW( ref ActCtx context );

        [DllImport( "kernel32.dll" )]
        static extern void ReleaseActCtx( IntPtr context );

        /// <summary>
        /// reads all manifests of the file; throws FileNotFoundException, InvalidDataException ( not a program file ) or
        /// IOException ( the file cannot be opened ) with the reason
        /// </summary>
        public static ManifestContent Read( string file )
        {
            FileInfo info = new FileInfo( file );
            if ( !info.Exists )
                throw new FileNotFoundException( $"'{file}' does not exist.", file );
            if ( info.Length == 0 )
                throw new InvalidDataException( $"'{file}' is not a program file: the file is empty." );
            IntPtr module = LoadLibraryExW( info.FullName, IntPtr.Zero, LoadAsDatafile | LoadAsImageResource );
            if ( module == IntPtr.Zero )
            {   // not loaded
                int code = Marshal.GetLastWin32Error( );
                string reason = new Win32Exception( code ).Message.TrimEnd( '.', ' ', '\r', '\n' );
                if ( code == 193 || code == 11 || code == 216 )   // not a valid program file, wrong format, wrong machine
                    throw new InvalidDataException( $"'{file}' is not a program file Windows can read ( {reason} )." );
                throw new IOException( $"'{file}' could not be opened ( {reason}, error {code} )." );
            }   // end: not loaded
            try
            {
                List<IntPtr> names = new List<IntPtr>( );
                List<string> stringNames = new List<string>( );
                EnumNames collect = ( m, t, name, p ) =>
                {   // a number or, rarely, a name
                    if ( ( name.ToInt64( ) >> 16 ) == 0 )
                        names.Add( name );
                    else
                        stringNames.Add( Marshal.PtrToStringUni( name ) ?? "" );
                    return ( true );
                };   // end: a number or a name
                if ( !EnumResourceNamesW( module, ( IntPtr )RtManifest, collect, IntPtr.Zero ) )
                {   // none, or an error
                    int code = Marshal.GetLastWin32Error( );
                    if ( code != ErrorResourceTypeNotFound && code != ErrorResourceDataNotFound && code != 0 )
                        throw new IOException( $"'{file}': the resources could not be read ( {new Win32Exception( code ).Message.TrimEnd( '.' )}, error {code} )." );
                }   // end: none, or an error
                GC.KeepAlive( collect );

                List<ManifestResource> manifests = new List<ManifestResource>( );
                foreach ( IntPtr name in names )
                {   // a manifest with a number
                    ( bool accepted, string reason ) = Accepts( info.FullName, name );
                    manifests.Add( new ManifestResource( "#" + name.ToInt64( ), Load( module, name, file ), accepted, reason ) );
                }   // end: a manifest with a number
                foreach ( string name in stringNames )
                {   // a manifest with a name instead of a number
                    IntPtr text = Marshal.StringToHGlobalUni( name );
                    try
                    {
                        ( bool accepted, string reason ) = Accepts( info.FullName, text );
                        manifests.Add( new ManifestResource( name, Load( module, text, file ), accepted, reason ) );
                    }
                    finally
                    {
                        Marshal.FreeHGlobal( text );
                    }
                }   // end: a manifest with a name
                return ( new ManifestContent( info.FullName, manifests ) );
            }
            finally
            {
                FreeLibrary( module );
            }

        }   // end: ManifestContent Read

        /// <summary>
        /// asks Windows itself whether it accepts the manifest: CreateActCtx makes the activation context from this resource
        /// of the file, as the loader does before a program starts; nothing is started, the context is released at once
        /// </summary>
        static ( bool Accepted, string Reason ) Accepts( string file, IntPtr resource )
        {
            ActCtx context = new ActCtx
            {
                Size = Marshal.SizeOf<ActCtx>( ),
                Flags = ActCtxResourceNameValid,
                Source = file,
                ResourceName = resource
            };
            IntPtr handle = CreateActCtxW( ref context );
            if ( handle == new IntPtr( -1 ) )
            {   // refused
                int code = Marshal.GetLastWin32Error( );
                return ( false, $"{new Win32Exception( code ).Message.TrimEnd( '.', ' ', '\r', '\n' )}, error {code}" );
            }   // end: refused
            ReleaseActCtx( handle );
            return ( true, "" );

        }   // end: ( bool, string ) Accepts

        /// <summary>
        /// the bytes of one manifest resource, copied out before the file is freed
        /// </summary>
        static byte[ ] Load( IntPtr module, IntPtr name, string file )
        {
            IntPtr found = FindResourceW( module, name, ( IntPtr )RtManifest );
            if ( found == IntPtr.Zero )
                throw new IOException( $"'{file}': a manifest is listed but cannot be found ( error {Marshal.GetLastWin32Error( )} )." );
            uint size = SizeofResource( module, found );
            if ( size > MaxBytes )
                throw new InvalidDataException( $"'{file}': a manifest has {size:N0} bytes, more than the {MaxBytes:N0} shown here." );
            IntPtr data = LockResource( LoadResource( module, found ) );
            if ( data == IntPtr.Zero && size > 0 )
                throw new IOException( $"'{file}': a manifest cannot be loaded ( error {Marshal.GetLastWin32Error( )} )." );
            byte[ ] bytes = new byte[ size ];
            if ( size > 0 )
                Marshal.Copy( data, bytes, 0, ( int )size );
            return ( bytes );

        }   // end: byte[] Load

        /// <summary>
        /// the text of a manifest: UTF-16 or UTF-8 by its byte order mark; without a mark UTF-16 when the first character is
        /// '&lt;' in UTF-16 ( as the XML standard finds it, appendix F ), otherwise UTF-8; the mark itself is left out
        /// </summary>
        public static string Text( byte[ ] bytes )
        {
            if ( bytes.Length >= 2 && bytes[ 0 ] == 0xFF && bytes[ 1 ] == 0xFE )
                return ( Encoding.Unicode.GetString( bytes, 2, bytes.Length - 2 ) );
            if ( bytes.Length >= 2 && bytes[ 0 ] == 0xFE && bytes[ 1 ] == 0xFF )
                return ( Encoding.BigEndianUnicode.GetString( bytes, 2, bytes.Length - 2 ) );
            if ( bytes.Length >= 3 && bytes[ 0 ] == 0xEF && bytes[ 1 ] == 0xBB && bytes[ 2 ] == 0xBF )
                return ( Encoding.UTF8.GetString( bytes, 3, bytes.Length - 3 ) );
            if ( bytes.Length >= 2 && bytes[ 0 ] == 0x3C && bytes[ 1 ] == 0x00 )
                return ( Encoding.Unicode.GetString( bytes ) );
            if ( bytes.Length >= 2 && bytes[ 0 ] == 0x00 && bytes[ 1 ] == 0x3C )
                return ( Encoding.BigEndianUnicode.GetString( bytes ) );
            return ( Encoding.UTF8.GetString( bytes ) );

        }   // end: string Text

        /// <summary>
        /// the manifests in words: execution level, supported Windows, DPI, other settings, what the program needs; an
        /// unknown value is named as unknown, not counted as good
        /// </summary>
        public static List<string> Describe( ManifestContent content )
        {
            List<string> text = new List<string>( );
            text.Add( $"Manifest of {Path.GetFileName( content.File )}:" );
            if ( content.Manifests.Count == 0 )
            {   // none
                text.Add( "  none: the file has no manifest ( no resource of type 24 )." );
                text.Add( "Result: no manifest; for a program Windows decides itself how to start it ( rights, DPI, Windows version )." );
                return ( text );
            }   // end: none
            foreach ( ManifestResource manifest in content.Manifests )
            {   // each manifest
                text.Add( $"  resource {manifest.Name} ( {Purpose( manifest.Name )} ), {manifest.Bytes.Length:N0} bytes:" );
                if ( manifest.Accepted == true )
                    text.Add( "    Windows on this computer accepts this manifest ( CreateActCtx, as the loader does ): yes." );
                else if ( manifest.Accepted == false )
                    text.Add( $"    Windows on this computer accepts this manifest ( CreateActCtx, as the loader does ): no ( {manifest.WindowsReason} )." );
                string xml = Text( manifest.Bytes );
                List<string> prefixes = Prefixes( xml );
                XElement root;
                try
                {
                    root = Parse( xml, new List<string>( ) );
                }
                catch ( XmlException ) when ( prefixes.Count > 0 )
                {   // prefixes used without being declared ( the message of the error depends on the language, so not read ): read it again with them given
                    try
                    {
                        root = Parse( xml, prefixes );
                    }
                    catch ( XmlException error )
                    {   // not XML even so
                        text.Add( $"    not valid XML ( {error.Message.TrimEnd( '.' )} )." );
                        continue;
                    }   // end: not XML even so
                    text.Add( $"    note: the prefix{( prefixes.Count == 1 ? "" : "es" )} {string.Join( ", ", prefixes.Select( p => "'" + p + "'" ) )} {( prefixes.Count == 1 ? "is" : "are" )} used without being declared; strict XML readers refuse it ( mt too ), it is read here all the same." );
                }   // end: a prefix used without being declared
                catch ( XmlException error )
                {   // not XML
                    text.Add( $"    not valid XML ( {error.Message.TrimEnd( '.' )} )." );
                    continue;
                }   // end: not XML
                text.AddRange( Explain( root ) );
            }   // end: each manifest
            text.Add( $"Result: {( content.Manifests.Count == 1 ? "1 manifest" : $"{content.Manifests.Count} manifests" )} read; values not known here are named as unknown, other settings are only listed." );
            return ( text );

        }   // end: List<string> Describe

        /// <summary>
        /// reads the XML without DTD; the prefixes given are known in advance ( for a manifest that uses one without declaring it )
        /// </summary>
        static XElement Parse( string xml, List<string> prefixes )
        {
            XmlNamespaceManager known = new XmlNamespaceManager( new NameTable( ) );
            foreach ( string prefix in prefixes )
                known.AddNamespace( prefix, "urn:undeclared:" + prefix );
            XmlReaderSettings settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using StringReader input = new StringReader( xml );
            using XmlReader reader = XmlReader.Create( input, settings, new XmlParserContext( null, known, null, XmlSpace.None ) );
            return ( XDocument.Load( reader ).Root ?? throw new XmlException( "no root element" ) );

        }   // end: XElement Parse

        /// <summary>
        /// the prefixes of element and attribute names in the text ( "asmv3" in "&lt;asmv3:application" ) that are declared nowhere
        /// in it ( no xmlns:asmv3 ), without xml and xmlns
        /// </summary>
        static List<string> Prefixes( string xml )
        {
            HashSet<string> declared = Regex.Matches( xml, @"xmlns:([A-Za-z_][\w.-]*)\s*=" ).Select( m => m.Groups[ 1 ].Value ).ToHashSet( StringComparer.Ordinal );
            return ( Regex.Matches( xml, @"(?:</?|\s)([A-Za-z_][\w.-]*):[A-Za-z_][\w.-]*" )
                .Select( m => m.Groups[ 1 ].Value ).Where( p => p != "xml" && p != "xmlns" ).Where( p => !declared.Contains( p ) )
                .Distinct( StringComparer.Ordinal ).ToList( ) );

        }   // end: List<string> Prefixes

        /// <summary>
        /// the lines for one manifest
        /// </summary>
        static List<string> Explain( XElement root )
        {
            List<string> text = new List<string>( );
            XElement? identity = root.Elements( ).FirstOrDefault( e => e.Name.LocalName == "assemblyIdentity" );
            text.Add( $"    name: {Show( Attribute( identity, "name" ) )}, version {Show( Attribute( identity, "version" ) )}." );

            XElement? level = root.Descendants( ).FirstOrDefault( e => e.Name.LocalName == "requestedExecutionLevel" );
            if ( level == null )
                text.Add( "    rights: no execution level in the manifest." );
            else
            {   // execution level
                string value = Attribute( level, "level" );
                text.Add( $"    rights: {Show( value )}: {( levels.TryGetValue( value, out string? words ) ? words : "unknown value" )}." );
                string ui = Attribute( level, "uiAccess" );
                if ( ui.Equals( "true", StringComparison.OrdinalIgnoreCase ) )
                    text.Add( "    uiAccess: true: may control the windows of other programs, even of programs with higher rights; Windows allows it only for signed programs in a protected folder." );
                else if ( ui.Length > 0 && !ui.Equals( "false", StringComparison.OrdinalIgnoreCase ) )
                    text.Add( $"    uiAccess: {ui}: unknown value." );
            }   // end: execution level

            List<string> ids = root.Descendants( ).Where( e => e.Name.LocalName == "supportedOS" ).Select( e => Attribute( e, "Id" ) ).ToList( );
            if ( ids.Count == 0 )
                text.Add( "    supported Windows: none named; Windows then treats the program as made for an older Windows." );
            else
                text.Add( "    supported Windows: " + string.Join( ", ", ids.Select( id => systems.TryGetValue( id, out string? name ) ? name : $"unknown ( {id} )" ) ) + "." );

            XElement? dpiAwareness = root.Descendants( ).FirstOrDefault( e => e.Name.LocalName == "dpiAwareness" );
            XElement? dpiAware = root.Descendants( ).FirstOrDefault( e => e.Name.LocalName == "dpiAware" );
            if ( dpiAwareness == null && dpiAware == null )
                text.Add( "    DPI: nothing named." );
            if ( dpiAwareness != null )
            {   // newer setting, a list: Windows takes the first value it knows
                string first = dpiAwareness.Value.Split( ',' ).Select( v => v.Trim( ) ).FirstOrDefault( v => v.Length > 0 ) ?? "";
                text.Add( $"    DPI ( dpiAwareness, from Windows 10 1607 ): {Show( dpiAwareness.Value.Trim( ) )}; first value: {( dpiWords.TryGetValue( first, out string? words ) ? words : "unknown value" )}." );
            }   // end: newer setting
            if ( dpiAware != null )
            {   // older setting
                string value = dpiAware.Value.Trim( );
                text.Add( $"    DPI ( dpiAware{( dpiAwareness != null ? ", used only where dpiAwareness is not known" : "" )} ): {Show( value )}: {( dpiWords.TryGetValue( value, out string? words ) ? words : "unknown value" )}." );
            }   // end: older setting

            string[ ] known = { "dpiAware", "dpiAwareness" };
            List<string> others = root.Descendants( ).Where( e => e.Name.LocalName == "windowsSettings" )
                .SelectMany( e => e.Elements( ) ).Where( e => !known.Contains( e.Name.LocalName ) )
                .Select( e => $"{e.Name.LocalName} = {e.Value.Trim( )}" ).ToList( );
            if ( others.Count > 0 )
                text.Add( "    other settings ( not explained here ): " + string.Join( "; ", others ) + "." );

            List<string> needs = root.Descendants( ).Where( e => e.Name.LocalName == "dependentAssembly" )
                .Select( e => e.Elements( ).FirstOrDefault( i => i.Name.LocalName == "assemblyIdentity" ) )
                .Select( i => $"{Show( Attribute( i, "name" ) )} {Attribute( i, "version" )}".Trim( ) ).ToList( );
            if ( needs.Count > 0 )
                text.Add( "    needs: " + string.Join( "; ", needs ) + ( needs.Any( n => n.StartsWith( "Microsoft.Windows.Common-Controls 6" ) ) ? " ( Common-Controls 6: the newer look of buttons and lists )" : "" ) + "." );
            return ( text );

        }   // end: List<string> Explain

        /// <summary>
        /// what the resource number means
        /// </summary>
        static string Purpose( string name )
        {
            return ( name switch
            {
                "#1" => "for a program",
                "#2" => "for a DLL",
                "#3" => "for a DLL, not used by the system loader",
                _ => name.StartsWith( "#" ) ? "number not used by Windows itself" : "name not used by Windows itself"
            } );

        }   // end: string Purpose

        /// <summary>
        /// an attribute of the element as text, empty when missing
        /// </summary>
        static string Attribute( XElement? element, string name )
        {
            return ( ( string? )element?.Attribute( name ) ?? "" );

        }   // end: string Attribute

        /// <summary>
        /// a value for the text, "none" when empty
        /// </summary>
        static string Show( string value )
        {
            return ( value.Length == 0 ? "none" : value );

        }   // end: string Show

    }   // end: ManifestReader

}   // end: namespace WindowsHelloDemo

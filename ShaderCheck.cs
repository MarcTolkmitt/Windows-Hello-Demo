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
using System.Text;

namespace WindowsHelloDemo
{
    /// <summary>
    /// the result of one compiler run: whether it worked, exit code, first message, the bytes of the shader and its container
    /// </summary>
    public sealed record CompileResult( bool Ok, int ExitCode, string Message, byte[ ]? Bytes, string Container, long Milliseconds )
    {
        /// <summary>the listing of the compiler ( /Fc, -Fc ) when it was asked for and written, else null ( since 0.1.1 )</summary>
        public string? Listing { get; init; }
    }   // end: CompileResult

    /// <summary>
    /// the counts of a bitwise comparison of the results of a shader with the two ways of the CPU
    /// </summary>
    public sealed record Comparison( int Count, int TwoRoundings, int Fused, int Neither, int WaysDiffer, string? FirstNeither );

    /// <summary>
    /// Chapter 12: DirectX shaders with the two compilers of the Windows SDK and Direct3D 11 without any package.
    /// fxc translates HLSL into DXBC ( shader model 5 ), dxc into DXIL ( shader model 6 ). The same small compute shader,
    /// y = 1.1 * x + 0.3, runs on the graphics card and on WARP ( the software device of Windows ), and its results are
    /// compared bit by bit with the CPU, once with two roundings ( multiply, round, add, round ) and once fused ( one rounding ).
    /// Direct3D is called through its COM interfaces directly: a function pointer by its place in the vtable ( index from the
    /// headers of the Windows SDK, d3d11.h, dxgi.h ); nothing is shown by this class, it gives lines of text.
    /// Measured before ( 11.12.26, LAPTOP25, Intel(R) Graphics, journal Kapitel12/Laeufe/shaderprobe-1..3.txt ): fxc writes
    /// "mad" for the line, which lets the driver choose: the Intel graphics fused all 1,000,003 values, WARP rounded twice; the
    /// two ways differ in 299,673 values. With the keyword "precise" fxc writes mul and add, and both devices agree with two
    /// roundings. DXIL is refused by Direct3D 11 ( E_INVALIDARG ); it needs Direct3D 12, shown by D3D12Check ( since 0.1.1 ).
    /// Since 0.2.0 only that refusal counts as expected ( DxilOnD3D11 ), and the comment of Inputs says how its values wrap.
    /// created on: 11.12.26
    /// last edit: 14.12.26
    /// </summary>
    public static unsafe class ShaderCheck
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.2.0";

        /// <summary>number of values; not a multiple of 64, so the last thread group is only partly used</summary>
        public const int Count = 1_000_003;

        /// <summary>factor of the shader</summary>
        public const float Factor = 1.1f;

        /// <summary>summand of the shader</summary>
        public const float Summand = 0.3f;

        /// <summary>time limit of a compiler run in seconds ( measured: fxc and dxc under 1 s )</summary>
        public const int Limit = 60;

        /// <summary>D3D_DRIVER_TYPE_HARDWARE: the graphics card</summary>
        public const int Hardware = 1;

        /// <summary>D3D_DRIVER_TYPE_WARP: the software device of Windows</summary>
        public const int Warp = 5;

        /// <summary>the compute shader: y = 1.1 * x + 0.3 for every value of X</summary>
        public const string Source =
            "// Windows-Hello-Demo, chapter 12: y = 1.1 * x + 0.3\n" +
            "StructuredBuffer<float> X : register( t0 );\n" +
            "RWStructuredBuffer<float> Y : register( u0 );\n" +
            "\n" +
            "[numthreads( 64, 1, 1 )]\n" +
            "void main( uint3 id : SV_DispatchThreadID )\n" +
            "{\n" +
            "    uint n, stride;\n" +
            "    X.GetDimensions( n, stride );\n" +
            "    if ( id.x < n )\n" +
            "        Y[ id.x ] = 1.1f * X[ id.x ] + 0.3f;\n" +
            "}\n";

        /// <summary>the same shader with "precise": the compiler may not fuse multiply and add</summary>
        public static string PreciseSource => Source.Replace( "Y[ id.x ] = 1.1f * X[ id.x ] + 0.3f;", "{ precise float r = 1.1f * X[ id.x ] + 0.3f; Y[ id.x ] = r; }" );

        /// <summary>the same shader with a missing semicolon: both compilers must refuse it</summary>
        public static string BrokenSource => Source.Replace( "uint n, stride;", "uint n, stride" );

        /// <summary>folder for the shader files: %LOCALAPPDATA%\Windows-Hello-Demo\Shaders</summary>
        public static string Folder => Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.LocalApplicationData ), "Windows-Hello-Demo", "Shaders" );

        // ---------------------------------------------     the compilers

        /// <summary>
        /// the parts of a DXBC container ( DXIL comes in the same container ): name and size of each part, null if the bytes
        /// are not a container; also null if a part points outside the bytes
        /// </summary>
        public static List<string>? Parts( byte[ ] bytes )
        {
            if ( bytes.Length < 32 || Encoding.ASCII.GetString( bytes, 0, 4 ) != "DXBC" )
                return ( null );
            uint count = BitConverter.ToUInt32( bytes, 28 );
            if ( count > 64 || 32 + 4 * count > bytes.Length )
                return ( null );
            List<string> parts = new List<string>( );
            for ( int i = 0; i < count; i++ )
            {   // one part
                long place = BitConverter.ToUInt32( bytes, 32 + 4 * i );
                if ( place + 8 > bytes.Length )
                    return ( null );
                parts.Add( Encoding.ASCII.GetString( bytes, ( int ) place, 4 ) + " " + BitConverter.ToUInt32( bytes, ( int ) place + 4 ) );
            }   // end: one part
            return ( parts );

        }   // end: List<string>? Parts

        /// <summary>
        /// a line about a container: size, whether the checksum is set ( the compiler signs the container so that Direct3D
        /// accepts it ), the parts
        /// </summary>
        public static string Container( byte[ ] bytes )
        {
            List<string>? parts = Parts( bytes );
            if ( parts == null )
                return ( $"{bytes.Length} bytes, not a DXBC container" );
            bool zero = bytes.Skip( 4 ).Take( 16 ).All( b => b == 0 );
            return ( $"{bytes.Length} bytes, checksum {( zero ? "zero" : "set" )}, {parts.Count} parts: {string.Join( ", ", parts )}" );

        }   // end: string Container

        /// <summary>
        /// an exit code as text: a negative one as HRESULT in hex ( dxc ends with 0x80004005 on an error ), others as number
        /// </summary>
        public static string ExitText( int code ) => code < 0 ? $"0x{code:X8}" : code.ToString( System.Globalization.CultureInfo.InvariantCulture );

        /// <summary>
        /// the first line of a text that is not empty, or "( no message )"
        /// </summary>
        public static string FirstLine( string text ) => text.Split( '\n' ).Select( l => l.Trim( ) ).FirstOrDefault( l => l.Length > 0 ) ?? "( no message )";

        /// <summary>
        /// Compiles a source with fxc ( profile cs_5_0 ) or dxc ( cs_6_0 ) of the Windows SDK into the folder; the tool runs only
        /// after its signature was found valid, with fixed arguments and a time limit, without a window. Never throws.
        /// </summary>
        /// <param name="tool">"fxc.exe" or "dxc.exe"</param>
        /// <param name="source">HLSL text</param>
        /// <param name="profile">cs_5_0 for fxc, cs_6_0 for dxc</param>
        /// <param name="folder">folder for the source and the result</param>
        /// <param name="name">name of the files without extension</param>
        /// <param name="extra">one more switch first on the line, e.g. "-Gis" ( since 0.1.1, chapter 12 with Direct3D 12 )</param>
        /// <param name="listing">also write the listing ( name.lst ) and give it in Listing ( since 0.1.1 )</param>
        public static CompileResult Compile( string tool, string source, string profile, string folder, string name, string? extra = null, bool listing = false )
        {
            try
            {
                string? path = SignatureCheck.SdkToolPath( tool );
                if ( path == null )
                    return ( new CompileResult( false, -1, $"{tool} was not found: it is part of the Windows SDK", null, "", 0 ) );
                SignatureResult own = SignatureCheck.Check( path );
                if ( !own.Valid )
                    return ( new CompileResult( false, -1, $"{tool} not started, its own signature is not valid: " + own.Text, null, "", 0 ) );
                return ( CompileWith( path, source, profile, folder, name, extra, listing ) );
            }
            catch ( Exception error )
            {   // the demo goes on
                return ( new CompileResult( false, -1, "could not compile: " + error.Message, null, "", 0 ) );
            }   // end: the demo goes on

        }   // end: CompileResult Compile

        /// <summary>
        /// as Compile, with a tool whose signature was checked ( the test calls it with a program that is not a compiler )
        /// </summary>
        public static CompileResult CompileWith( string path, string source, string profile, string folder, string name, string? extra = null, bool listing = false )
        {
            Directory.CreateDirectory( folder );
            string input = Path.Combine( folder, name + ".hlsl" );
            string output = Path.Combine( folder, name + ( profile.StartsWith( "cs_6", StringComparison.Ordinal ) ? ".dxil" : ".cso" ) );
            string list = Path.Combine( folder, name + ".lst" );
            File.WriteAllText( input, source, new UTF8Encoding( false ) );
            if ( File.Exists( output ) )
                File.Delete( output );   // an old result must not count as a new one
            if ( File.Exists( list ) )
                File.Delete( list );     // nor an old listing
            bool fxc = Path.GetFileName( path ).Equals( "fxc.exe", StringComparison.OrdinalIgnoreCase );
            string[ ] arguments = fxc
                ? new[ ] { "/nologo", "/T", profile, "/E", "main", "/Fo", output, input }
                : new[ ] { "-T", profile, "-E", "main", "-Fo", output, input };
            List<string> line = new List<string>( arguments );
            if ( listing )
                line.InsertRange( line.Count - 1, new[ ] { fxc ? "/Fc" : "-Fc", list } );
            if ( extra != null )
                line.Insert( 0, extra );
            Stopwatch watch = Stopwatch.StartNew( );
            ( int code, string text ) = Run( path, line );
            long ms = watch.ElapsedMilliseconds;
            if ( code != 0 || !File.Exists( output ) )
                return ( new CompileResult( false, code, FirstLine( text ), null, "", ms ) );
            byte[ ] bytes = File.ReadAllBytes( output );
            return ( new CompileResult( true, 0, text.Trim( ).Length > 0 ? FirstLine( text ) : "", bytes, Container( bytes ), ms )
                { Listing = listing && File.Exists( list ) ? File.ReadAllText( list ) : null } );

        }   // end: CompileResult CompileWith

        /// <summary>
        /// runs a program with fixed arguments and the time limit; exit code and all output ( errors first ); after the limit
        /// the program and its children are stopped and an exception tells it
        /// </summary>
        static ( int, string ) Run( string program, IEnumerable<string> arguments )
        {
            ProcessStartInfo start = new ProcessStartInfo( program ) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach ( string argument in arguments )
                start.ArgumentList.Add( argument );
            using Process process = Process.Start( start ) ?? throw new InvalidOperationException( "the process did not start" );
            Task<string> output = process.StandardOutput.ReadToEndAsync( );
            Task<string> errors = process.StandardError.ReadToEndAsync( );
            if ( !process.WaitForExit( Limit * 1000 ) )
            {   // hangs
                process.Kill( true );
                throw new TimeoutException( $"{Path.GetFileName( program )} ran longer than {Limit} s and was stopped" );
            }   // end: hangs
            process.WaitForExit( );   // the output is complete only then
            return ( process.ExitCode, errors.Result + output.Result );

        }   // end: ( int, string ) Run

        // ---------------------------------------------     the comparison

        /// <summary>
        /// the input values: integers divided by 13, so that most of them are not exact in binary. The product i * 7919 leaves
        /// the range of int from i = 271,181 on and wraps ( unchecked ); so the integers lie in -10005 ... 10005 only up to there
        /// and in -30015 ... 10005 for all 1,000,003 values ( counted 14.12.26 ). Kept as it is: every number measured in
        /// chapter 12 comes from these values, and the CPU and the devices get the same ones ( since 0.2.0 said so here ).
        /// </summary>
        public static float[ ] Inputs( int count )
        {
            float[ ] x = new float[ count ];
            for ( int i = 0; i < count; i++ )
                x[ i ] = ( ( i * 7919 ) % 20011 - 10005 ) / 13.0f;
            return ( x );

        }   // end: float[ ] Inputs

        /// <summary>
        /// two roundings: multiply, round to float, add, round to float ( a separate variable keeps the JIT from fusing )
        /// </summary>
        public static float TwoRoundings( float x )
        {
            float product = Factor * x;
            return ( product + Summand );

        }   // end: float TwoRoundings

        /// <summary>
        /// one rounding: multiply and add exactly, round once
        /// </summary>
        public static float Fused( float x ) => MathF.FusedMultiplyAdd( Factor, x, Summand );

        /// <summary>
        /// compares the results bit by bit with both ways of the CPU; counts the values equal to each way, those equal to
        /// neither ( the first as an example ), and where the two ways differ themselves
        /// </summary>
        public static Comparison Compare( float[ ] x, float[ ] y )
        {
            if ( x.Length != y.Length )
                throw new ArgumentException( $"{x.Length} inputs, {y.Length} results" );
            int two = 0, fused = 0, neither = 0, differ = 0;
            string? first = null;
            for ( int i = 0; i < x.Length; i++ )
            {   // one value
                int a = BitConverter.SingleToInt32Bits( TwoRoundings( x[ i ] ) );
                int f = BitConverter.SingleToInt32Bits( Fused( x[ i ] ) );
                int g = BitConverter.SingleToInt32Bits( y[ i ] );
                if ( a != f )
                    differ++;
                if ( g == a )
                    two++;
                if ( g == f )
                    fused++;
                if ( g != a && g != f )
                {   // neither
                    neither++;
                    first ??= $"index {i}: x = {x[ i ]:R}, device {y[ i ]:R}, two roundings {TwoRoundings( x[ i ] ):R}, fused {Fused( x[ i ] ):R}";
                }   // end: neither
            }   // end: one value
            return ( new Comparison( x.Length, two, fused, neither, differ, first ) );

        }   // end: Comparison Compare

        /// <summary>
        /// what a comparison says: all values like two roundings, all fused, all both ( when the ways never differ ), or mixed
        /// </summary>
        public static string Verdict( Comparison c )
        {
            if ( c.Neither > 0 )
                return ( $"{c.Neither} values match neither way" );
            if ( c.WaysDiffer == 0 )
                return ( "the two ways never differ for these values, so this tells nothing" );
            if ( c.TwoRoundings == c.Count )
                return ( "rounds twice: multiply and add apart" );
            if ( c.Fused == c.Count )
                return ( "fused: one rounding for multiply and add" );
            return ( $"mixed: {c.Count - c.Fused} values rounded twice, {c.Count - c.TwoRoundings} fused" );

        }   // end: string Verdict

        // ---------------------------------------------     Direct3D 11

        [StructLayout( LayoutKind.Sequential )]
        struct BufferDesc
        {
            public uint ByteWidth;
            public int Usage;
            public uint BindFlags;
            public uint CpuAccessFlags;
            public uint MiscFlags;
            public uint StructureByteStride;
        }   // end: BufferDesc

        [StructLayout( LayoutKind.Sequential )]
        struct SubresourceData
        {
            public void* SysMem;
            public uint Pitch;
            public uint SlicePitch;
        }   // end: SubresourceData

        [StructLayout( LayoutKind.Sequential )]
        struct MappedSubresource
        {
            public void* Data;
            public uint RowPitch;
            public uint DepthPitch;
        }   // end: MappedSubresource

        [DllImport( "d3d11.dll" )]
        static extern int D3D11CreateDevice( IntPtr adapter, int driverType, IntPtr software, uint flags, int* levels, uint count,
            uint sdkVersion, out IntPtr device, out int level, out IntPtr context );

        /*  places in the vtables ( d3d11.h, dxgi.h of the Windows SDK; IUnknown takes 0 to 2 ):
         *  - ID3D11Device: CreateBuffer 3, CreateShaderResourceView 7, CreateUnorderedAccessView 8, CreateComputeShader 18,
         *    CheckFeatureSupport 33, GetFeatureLevel 37
         *  - ID3D11DeviceContext: Map 14, Unmap 15, Dispatch 41, CopyResource 47, CSSetShaderResources 67,
         *    CSSetUnorderedAccessViews 68, CSSetShader 69
         *  - IDXGIDevice: GetAdapter 7; IDXGIAdapter: GetDesc 8
         */

        /// <summary>
        /// the name of a driver type for the lines: "graphics card" or "WARP"
        /// </summary>
        public static string DriverName( int driverType ) => driverType == Hardware ? "graphics card" : driverType == Warp ? "WARP" : $"driver type {driverType}";

        /// <summary>
        /// a feature level as text, e.g. 0xc100 as "12_1"
        /// </summary>
        public static string Level( int level ) => level == 0 ? "?" : $"{level >> 12}_{( level >> 8 ) & 0xF}";

        /// <summary>
        /// Lines about a device: adapter ( name, vendor, memory ), feature level, double precision in shaders. Never throws.
        /// </summary>
        public static List<string> Device( int driverType )
        {
            List<string> words = new List<string>( );
            IntPtr device = IntPtr.Zero, context = IntPtr.Zero;
            try
            {
                int hr = Create( driverType, out device, out context, out int level );
                if ( hr < 0 )
                {   // no device
                    words.Add( $"  {DriverName( driverType )}: no Direct3D 11 device ( 0x{hr:X8} )" );
                    return ( words );
                }   // end: no device
                words.Add( $"  {DriverName( driverType )}: {Adapter( device )}" );
                int doubles = 0;
                hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, int, void*, uint, int> ) Function( device, 33 ) )( device, 1, &doubles, 4 );   // D3D11_FEATURE_DOUBLES = 1
                words.Add( $"    feature level {Level( level )}, double precision in shaders: {( hr < 0 ? $"not known ( 0x{hr:X8} )" : doubles != 0 ? "yes" : "no" )}" );
            }
            catch ( Exception error )
            {   // the demo goes on
                words.Add( $"  {DriverName( driverType )}: " + error.Message );
            }   // end: the demo goes on
            finally
            {
                Release( context );
                Release( device );
            }
            return ( words );

        }   // end: List<string> Device

        /// <summary>
        /// creates a Direct3D 11 device of the driver type, feature level 12_1 down to 11_0
        /// </summary>
        static int Create( int driverType, out IntPtr device, out IntPtr context, out int level )
        {
            int* levels = stackalloc int[ ] { 0xc100, 0xc000, 0xb100, 0xb000 };
            return ( D3D11CreateDevice( IntPtr.Zero, driverType, IntPtr.Zero, 0, levels, 4, 7, out device, out level, out context ) );

        }   // end: int Create

        /// <summary>
        /// Runs a compiled shader on the device over the inputs and gives the results; throws with the name of the step that
        /// failed ( HRESULT ). DXIL is refused here by Direct3D 11 ( CreateComputeShader, E_INVALIDARG ).
        /// </summary>
        public static float[ ] Execute( int driverType, byte[ ] shader, float[ ] x )
        {
            IntPtr device = IntPtr.Zero, context = IntPtr.Zero;
            IntPtr cs = IntPtr.Zero, bx = IntPtr.Zero, by = IntPtr.Zero, staging = IntPtr.Zero, srv = IntPtr.Zero, uav = IntPtr.Zero;
            try
            {
                Check( "D3D11CreateDevice", Create( driverType, out device, out context, out _ ) );
                int hr;
                fixed ( byte* p = shader )
                    hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, void*, nuint, IntPtr, IntPtr*, int> ) Function( device, 18 ) )( device, p, ( nuint ) shader.Length, IntPtr.Zero, &cs );
                Check( "CreateComputeShader", hr );
                uint bytes = ( uint ) ( x.Length * 4 );
                BufferDesc d = new BufferDesc { ByteWidth = bytes, Usage = 0, BindFlags = 0x8, MiscFlags = 0x40, StructureByteStride = 4 };   // default, shader resource, structured
                fixed ( float* px = x )
                {   // input
                    SubresourceData init = new SubresourceData { SysMem = px };
                    hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, BufferDesc*, SubresourceData*, IntPtr*, int> ) Function( device, 3 ) )( device, &d, &init, &bx );
                }   // end: input
                Check( "CreateBuffer X", hr );
                d.BindFlags = 0x80;   // unordered access
                hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, BufferDesc*, SubresourceData*, IntPtr*, int> ) Function( device, 3 ) )( device, &d, null, &by );
                Check( "CreateBuffer Y", hr );
                BufferDesc s = new BufferDesc { ByteWidth = bytes, Usage = 3, BindFlags = 0, CpuAccessFlags = 0x20000, MiscFlags = 0x40, StructureByteStride = 4 };   // staging, CPU reads
                hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, BufferDesc*, SubresourceData*, IntPtr*, int> ) Function( device, 3 ) )( device, &s, null, &staging );
                Check( "CreateBuffer staging", hr );
                hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, void*, IntPtr*, int> ) Function( device, 7 ) )( device, bx, null, &srv );
                Check( "CreateShaderResourceView", hr );
                hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, void*, IntPtr*, int> ) Function( device, 8 ) )( device, by, null, &uav );
                Check( "CreateUnorderedAccessView", hr );

                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, uint, IntPtr*, void> ) Function( context, 67 ) )( context, 0, 1, &srv );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, uint, IntPtr*, uint*, void> ) Function( context, 68 ) )( context, 0, 1, &uav, null );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, IntPtr*, uint, void> ) Function( context, 69 ) )( context, cs, null, 0 );
                uint groups = ( uint ) ( ( x.Length + 63 ) / 64 );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, uint, uint, void> ) Function( context, 41 ) )( context, groups, 1, 1 );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, IntPtr, void> ) Function( context, 47 ) )( context, staging, by );
                MappedSubresource m;
                hr = ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, uint, int, uint, MappedSubresource*, int> ) Function( context, 14 ) )( context, staging, 0, 1, 0, &m );   // read, waits for the device
                Check( "Map", hr );
                float[ ] y = new float[ x.Length ];
                new ReadOnlySpan<float>( m.Data, x.Length ).CopyTo( y );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, uint, void> ) Function( context, 15 ) )( context, staging, 0 );
                return ( y );
            }
            finally
            {
                Release( uav );
                Release( srv );
                Release( staging );
                Release( by );
                Release( bx );
                Release( cs );
                Release( context );
                Release( device );
            }

        }   // end: float[ ] Execute

        /// <summary>
        /// name, vendor, device and memory of the adapter behind a device ( IDXGIDevice.GetAdapter, IDXGIAdapter.GetDesc )
        /// </summary>
        static string Adapter( IntPtr device )
        {
            Guid iid = new Guid( "54ec77fa-1377-44e6-8c32-88fd5f44c84c" );   // IDXGIDevice
            if ( Marshal.QueryInterface( device, in iid, out IntPtr dxgi ) < 0 )
                return ( "adapter not known" );
            IntPtr adapter = IntPtr.Zero;
            try
            {
                if ( ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr*, int> ) Function( dxgi, 7 ) )( dxgi, &adapter ) < 0 )
                    return ( "adapter not known" );
                byte* desc = stackalloc byte[ 512 ];   // DXGI_ADAPTER_DESC has 304 bytes
                if ( ( ( delegate* unmanaged[ Stdcall ]<IntPtr, byte*, int> ) Function( adapter, 8 ) )( adapter, desc ) < 0 )
                    return ( "adapter not known" );
                string name = new string( ( char* ) desc );
                uint vendor = *( uint* ) ( desc + 256 );
                uint id = *( uint* ) ( desc + 260 );
                ulong own = *( ulong* ) ( desc + 272 );
                ulong shared = *( ulong* ) ( desc + 288 );
                return ( $"{name} ( vendor 0x{vendor:X4}, device 0x{id:X4}, own memory {own / 1048576} MB, shared {shared / 1048576} MB )" );
            }
            finally
            {
                Release( adapter );
                Release( dxgi );
            }

        }   // end: string Adapter

        static void* Function( IntPtr instance, int index ) => ( *( void*** ) instance )[ index ];

        static void Release( IntPtr instance )
        {
            if ( instance != IntPtr.Zero )
                Marshal.Release( instance );

        }   // end: void Release

        static void Check( string step, int hr )
        {
            if ( hr < 0 )
                throw new InvalidOperationException( $"{step} failed ( 0x{hr:X8} )" );

        }   // end: void Check

        // ---------------------------------------------     the three menu items

        /// <summary>
        /// Menu item 1: the tools ( fxc, dxc and the two libraries of dxc, version and whether the signature is valid ) and the
        /// two devices. Never throws.
        /// </summary>
        public static List<string> ToolsAndDevices( )
        {
            List<string> words = new List<string> { "The tools of the Windows SDK:" };
            foreach ( string tool in new[ ] { "fxc.exe", "dxc.exe", "dxcompiler.dll", "dxil.dll" } )
            {   // one tool
                string? path = SignatureCheck.SdkToolPath( tool );
                if ( path == null )
                {   // missing
                    words.Add( $"  {tool}: not found" );
                    continue;
                }   // end: missing
                SignatureResult own = SignatureCheck.Check( path );
                words.Add( $"  {tool}: version {FileVersionInfo.GetVersionInfo( path ).ProductVersion}, signature {( own.Valid ? "valid" : "NOT valid: " + own.Text )}, {path}" );
            }   // end: one tool
            words.Add( "The devices of Direct3D 11:" );
            words.AddRange( Device( Hardware ) );
            words.AddRange( Device( Warp ) );
            return ( words );

        }   // end: List<string> ToolsAndDevices

        /// <summary>
        /// Menu item 2: the shader with fxc ( DXBC ) and dxc ( DXIL ), with precise, and the broken shader with both; one line
        /// per run ( result or reason ), files in Folder. Never throws.
        /// </summary>
        public static List<string> CompileAll( string folder )
        {
            List<string> words = new List<string> { "The shader ( y = 1.1 * x + 0.3 ), compiled into " + folder + ":" };
            void One( string what, string tool, string source, string profile, string name, bool shouldWork )
            {
                CompileResult r = Compile( tool, source, profile, folder, name );
                if ( r.Ok )
                    words.Add( $"  {what}: {r.Container} ( {r.Milliseconds} ms{( r.Message.Length > 0 ? ", message: " + r.Message : "" )} )" );
                else
                    words.Add( $"  {what}: {( shouldWork ? "FAILED" : "refused as it should be" )}, exit code {ExitText( r.ExitCode )}: {r.Message}" );
            }
            One( "fxc, cs_5_0 ( DXBC )", "fxc.exe", Source, "cs_5_0", "shader", true );
            One( "dxc, cs_6_0 ( DXIL )", "dxc.exe", Source, "cs_6_0", "shader", true );
            One( "fxc, cs_5_0 with precise", "fxc.exe", PreciseSource, "cs_5_0", "precise", true );
            One( "fxc, the broken shader", "fxc.exe", BrokenSource, "cs_5_0", "broken", false );
            One( "dxc, the broken shader", "dxc.exe", BrokenSource, "cs_6_0", "broken", false );
            words.Add( "  DXBC has the parts SHEX ( the code ) and RDEF ( the resources ); DXIL has the part DXIL ( LLVM bitcode ). Direct3D 11 takes DXBC only." );
            return ( words );

        }   // end: List<string> CompileAll

        /// <summary>
        /// Menu item 3: compiles the shader and its precise twin with fxc, runs both on the graphics card and on WARP over Count
        /// values, compares each bit by bit with the CPU, and tries the DXIL of dxc on Direct3D 11 ( must be refused ). Never throws.
        /// </summary>
        public static List<string> RunAndCompare( string folder )
        {
            List<string> words = new List<string>( );
            try
            {
                CompileResult plain = Compile( "fxc.exe", Source, "cs_5_0", folder, "shader" );
                CompileResult precise = Compile( "fxc.exe", PreciseSource, "cs_5_0", folder, "precise" );
                if ( !plain.Ok || !precise.Ok )
                {   // nothing to run
                    words.Add( "fxc could not compile the shader: " + ( plain.Ok ? precise.Message : plain.Message ) );
                    return ( words );
                }   // end: nothing to run
                float[ ] x = Inputs( Count );
                Comparison cpu = Compare( x, x.Select( TwoRoundings ).ToArray( ) );
                words.Add( $"y = 1.1 * x + 0.3 over {Count} values; on the CPU, two roundings and one rounding differ in {cpu.WaysDiffer} values:" );
                foreach ( int driver in new[ ] { Hardware, Warp } )
                {   // one device
                    foreach ( ( string what, byte[ ] bytes ) in new[ ] { ( "without precise", plain.Bytes! ), ( "with precise", precise.Bytes! ) } )
                    {   // one shader
                        try
                        {
                            Stopwatch watch = Stopwatch.StartNew( );
                            Comparison c = Compare( x, Execute( driver, bytes, x ) );
                            words.Add( $"  {DriverName( driver )}, {what}: equal to two roundings {c.TwoRoundings}, to one rounding {c.Fused}, to neither {c.Neither} ( {watch.ElapsedMilliseconds} ms ): {Verdict( c )}" );
                            if ( c.FirstNeither != null )
                                words.Add( "    first value that matches neither: " + c.FirstNeither );
                        }
                        catch ( Exception error )
                        {   // this device or shader fails, the others run
                            words.Add( $"  {DriverName( driver )}, {what}: " + error.Message );
                        }   // end: this device or shader fails
                    }   // end: one shader
                }   // end: one device
                CompileResult dxil = Compile( "dxc.exe", Source, "cs_6_0", folder, "shader" );
                if ( dxil.Ok )
                {   // DXIL on Direct3D 11
                    string? refusal = null;
                    try
                    {
                        Execute( Warp, dxil.Bytes!, new float[ 64 ] );
                    }
                    catch ( Exception error )
                    {   // refused, or failed somewhere else
                        refusal = error.Message;
                    }   // end: refused, or failed somewhere else
                    words.Add( DxilOnD3D11( refusal ) );
                }   // end: DXIL on Direct3D 11
                words.Add( "  fxc writes \"mad\" for multiply and add; the driver may fuse it or not. \"precise\" makes fxc write mul and add apart." );
            }
            catch ( Exception error )
            {   // the demo goes on
                words.Add( "Error: " + error.Message );
            }   // end: the demo goes on
            return ( words );

        }   // end: List<string> RunAndCompare

        /// <summary>
        /// the line about the DXIL on Direct3D 11: only CreateComputeShader with E_INVALIDARG is the refusal that is expected;
        /// any other error ( no device, another step, another code ) is named as such ( since 0.2.0; before, every error read
        /// "as expected" ); null means it was accepted
        /// </summary>
        public static string DxilOnD3D11( string? error )
        {
            if ( error == null )
                return ( "  DXIL on Direct3D 11: accepted ( not expected )" );
            if ( error.StartsWith( "CreateComputeShader failed ( 0x80070057 )", StringComparison.Ordinal ) )
                return ( "  DXIL on Direct3D 11: " + error + ", as expected: DXIL needs Direct3D 12" );
            return ( "  DXIL on Direct3D 11: not tried to the end, " + error );

        }   // end: string DxilOnD3D11

    }   // end: ShaderCheck

}   // end: namespace WindowsHelloDemo

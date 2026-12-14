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
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WindowsHelloDemo
{
    /// <summary>
    /// one form of the shader for Direct3D 12: name, compiler, profile, with precise or not, one more switch
    /// </summary>
    public sealed record ShaderForm( string Name, string Tool, string Profile, bool Precise, string? Switch );

    /// <summary>
    /// Chapter 12 with Direct3D 12: the same compute shader as ShaderCheck ( y = 1.1 * x + 0.3 ), now in five forms, DXBC of fxc
    /// ( cs_5_1 ) without and with precise, DXIL of dxc ( cs_6_0 ) without precise, with precise and with -Gis ( strict IEEE );
    /// each runs on every graphics card and on WARP and is compared bit by bit with the CPU ( ShaderCheck.Compare ).
    /// Direct3D 12 is called through its COM interfaces directly, as in ShaderCheck: a function pointer by its place in the
    /// vtable. The places come from d3d12.h, dxgi.h and dxgi1_4.h of the Windows SDK 10.0.26100, counted by the method marks
    /// DECLSPEC_XFGVIRT ( methods that return a struct stand there twice, in an #if and in its #else; counting the function
    /// pointer lines would give wrong places from the first of them on ). The sizes of the structures are checked against the
    /// C headers before anything runs.
    /// Difference to Direct3D 11: a root descriptor ( SRV, UAV straight in the root signature ) carries no length, so
    /// GetDimensions does not work through it; the number of values comes as a root constant. The root signature stands as an
    /// attribute in the HLSL, the device reads it from the compiled shader ( part RTS0 ).
    /// Measured before ( 11.12.26, LAPTOP25, Intel(R) Graphics, driver 32.0.101.7079, journal Kapitel12/Laeufe/d3d12probe-*.txt ):
    /// the Intel graphics fused every form except DXBC with precise, WARP rounded twice in all five; in DXIL the driver fuses
    /// even with precise and with -Gis, although dxc writes fmul and fadd without "fast" there.
    /// Since 0.1.1 the last line of the menu item is read from the listings of the three DXIL forms, not written in advance.
    /// Since 0.2.0 it names "contract" as well as "fast": in the LLVM of DXIL either flag lets multiply and add be fused.
    /// Since 0.2.1 an adapter whose description fails is released ( DescribeOrRelease ).
    /// created on: 11.12.26
    /// last edit: 14.12.26
    /// </summary>
    public static unsafe class D3D12Check
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.2.1";

        /// <summary>D3D_FEATURE_LEVEL_11_0, the least a Direct3D 12 device needs</summary>
        public const int MinimumLevel = 0xb000;

        /// <summary>D3D12_COMMAND_LIST_TYPE_COMPUTE: queue, allocator and list for compute only</summary>
        public const int Compute = 2;

        /// <summary>DXGI_ADAPTER_FLAG_SOFTWARE: such an adapter is skipped among the graphics cards, WARP comes on its own</summary>
        public const uint SoftwareAdapter = 2;

        // ---------------------------------------------     places in the vtables ( VtblIndex, journal Kapitel12/Laeufe )

        /// <summary>ID3D12Device::CreateCommandQueue</summary>
        public const int DeviceCreateCommandQueue = 8;
        /// <summary>ID3D12Device::CreateCommandAllocator</summary>
        public const int DeviceCreateCommandAllocator = 9;
        /// <summary>ID3D12Device::CreateComputePipelineState</summary>
        public const int DeviceCreateComputePipelineState = 11;
        /// <summary>ID3D12Device::CreateCommandList</summary>
        public const int DeviceCreateCommandList = 12;
        /// <summary>ID3D12Device::CreateRootSignature</summary>
        public const int DeviceCreateRootSignature = 16;
        /// <summary>ID3D12Device::CreateCommittedResource</summary>
        public const int DeviceCreateCommittedResource = 27;
        /// <summary>ID3D12Device::CreateFence</summary>
        public const int DeviceCreateFence = 36;
        /// <summary>ID3D12Device::GetDeviceRemovedReason</summary>
        public const int DeviceGetDeviceRemovedReason = 37;
        /// <summary>ID3D12CommandQueue::ExecuteCommandLists</summary>
        public const int QueueExecuteCommandLists = 10;
        /// <summary>ID3D12CommandQueue::Signal</summary>
        public const int QueueSignal = 14;
        /// <summary>ID3D12GraphicsCommandList::Close</summary>
        public const int ListClose = 9;
        /// <summary>ID3D12GraphicsCommandList::Dispatch</summary>
        public const int ListDispatch = 14;
        /// <summary>ID3D12GraphicsCommandList::CopyResource</summary>
        public const int ListCopyResource = 17;
        /// <summary>ID3D12GraphicsCommandList::ResourceBarrier</summary>
        public const int ListResourceBarrier = 26;
        /// <summary>ID3D12GraphicsCommandList::SetComputeRootSignature</summary>
        public const int ListSetComputeRootSignature = 29;
        /// <summary>ID3D12GraphicsCommandList::SetComputeRoot32BitConstant</summary>
        public const int ListSetComputeRoot32BitConstant = 33;
        /// <summary>ID3D12GraphicsCommandList::SetComputeRootShaderResourceView</summary>
        public const int ListSetComputeRootShaderResourceView = 39;
        /// <summary>ID3D12GraphicsCommandList::SetComputeRootUnorderedAccessView</summary>
        public const int ListSetComputeRootUnorderedAccessView = 41;
        /// <summary>ID3D12Fence::SetEventOnCompletion</summary>
        public const int FenceSetEventOnCompletion = 9;
        /// <summary>ID3D12Resource::Map</summary>
        public const int ResourceMap = 8;
        /// <summary>ID3D12Resource::Unmap</summary>
        public const int ResourceUnmap = 9;
        /// <summary>ID3D12Resource::GetGPUVirtualAddress</summary>
        public const int ResourceGetGPUVirtualAddress = 11;
        /// <summary>IDXGIFactory4::EnumAdapters1 ( inherited from IDXGIFactory1 )</summary>
        public const int FactoryEnumAdapters1 = 12;
        /// <summary>IDXGIFactory4::EnumWarpAdapter</summary>
        public const int FactoryEnumWarpAdapter = 27;
        /// <summary>IDXGIAdapter1::GetDesc1</summary>
        public const int AdapterGetDesc1 = 10;

        /// <summary>every place above with interface and method, for the test against the count of the headers</summary>
        public static readonly ( string Interface, string Method, int Place )[ ] Places =
        {
            ( "ID3D12Device", "CreateCommandQueue", DeviceCreateCommandQueue ),
            ( "ID3D12Device", "CreateCommandAllocator", DeviceCreateCommandAllocator ),
            ( "ID3D12Device", "CreateComputePipelineState", DeviceCreateComputePipelineState ),
            ( "ID3D12Device", "CreateCommandList", DeviceCreateCommandList ),
            ( "ID3D12Device", "CreateRootSignature", DeviceCreateRootSignature ),
            ( "ID3D12Device", "CreateCommittedResource", DeviceCreateCommittedResource ),
            ( "ID3D12Device", "CreateFence", DeviceCreateFence ),
            ( "ID3D12Device", "GetDeviceRemovedReason", DeviceGetDeviceRemovedReason ),
            ( "ID3D12CommandQueue", "ExecuteCommandLists", QueueExecuteCommandLists ),
            ( "ID3D12CommandQueue", "Signal", QueueSignal ),
            ( "ID3D12GraphicsCommandList", "Close", ListClose ),
            ( "ID3D12GraphicsCommandList", "Dispatch", ListDispatch ),
            ( "ID3D12GraphicsCommandList", "CopyResource", ListCopyResource ),
            ( "ID3D12GraphicsCommandList", "ResourceBarrier", ListResourceBarrier ),
            ( "ID3D12GraphicsCommandList", "SetComputeRootSignature", ListSetComputeRootSignature ),
            ( "ID3D12GraphicsCommandList", "SetComputeRoot32BitConstant", ListSetComputeRoot32BitConstant ),
            ( "ID3D12GraphicsCommandList", "SetComputeRootShaderResourceView", ListSetComputeRootShaderResourceView ),
            ( "ID3D12GraphicsCommandList", "SetComputeRootUnorderedAccessView", ListSetComputeRootUnorderedAccessView ),
            ( "ID3D12Fence", "SetEventOnCompletion", FenceSetEventOnCompletion ),
            ( "ID3D12Resource", "Map", ResourceMap ),
            ( "ID3D12Resource", "Unmap", ResourceUnmap ),
            ( "ID3D12Resource", "GetGPUVirtualAddress", ResourceGetGPUVirtualAddress ),
            ( "IDXGIFactory4", "EnumAdapters1", FactoryEnumAdapters1 ),
            ( "IDXGIFactory4", "EnumWarpAdapter", FactoryEnumWarpAdapter ),
            ( "IDXGIAdapter1", "GetDesc1", AdapterGetDesc1 ),
        };

        // ---------------------------------------------     IIDs ( MIDL_INTERFACE in the same headers )

        static readonly Guid IID_Device = new Guid( "189819f1-1db6-4b57-be54-1821339b85f7" );
        static readonly Guid IID_Queue = new Guid( "0ec870a6-5d7e-4c22-8cfc-5baae07616ed" );
        static readonly Guid IID_Allocator = new Guid( "6102dee4-af59-4b09-b999-b44d73f09b24" );
        static readonly Guid IID_List = new Guid( "5b160d0f-ac1b-4185-8ba8-b3ae42a5a455" );
        static readonly Guid IID_Fence = new Guid( "0a753dcf-c4d8-4b91-adf6-be5a60d95a76" );
        static readonly Guid IID_Resource = new Guid( "696442be-a72e-4059-bc79-5b5c98040fad" );
        static readonly Guid IID_Pso = new Guid( "765a30f3-f624-4c6f-a828-ace948622445" );
        static readonly Guid IID_RootSignature = new Guid( "c54a6b66-72df-4ee8-8be5-a946a1429214" );
        static readonly Guid IID_Factory4 = new Guid( "1bc6ea02-ef36-464f-bf0c-21ca39e5168a" );
        static readonly Guid IID_Adapter1 = new Guid( "29038f61-3839-4626-91fd-086879011a05" );

        // ---------------------------------------------     structures ( x64 )

        [StructLayout( LayoutKind.Sequential )]
        struct HeapProperties
        {
            public int Type;
            public int CpuPageProperty;
            public int MemoryPoolPreference;
            public uint CreationNodeMask;
            public uint VisibleNodeMask;
        }   // end: HeapProperties

        [StructLayout( LayoutKind.Sequential )]
        struct ResourceDesc
        {
            public int Dimension;
            public ulong Alignment;
            public ulong Width;
            public uint Height;
            public ushort DepthOrArraySize;
            public ushort MipLevels;
            public int Format;
            public uint SampleCount;
            public uint SampleQuality;
            public int Layout;
            public int Flags;
        }   // end: ResourceDesc

        [StructLayout( LayoutKind.Sequential )]
        struct QueueDesc
        {
            public int Type;
            public int Priority;
            public int Flags;
            public uint NodeMask;
        }   // end: QueueDesc

        [StructLayout( LayoutKind.Sequential )]
        struct ComputePsoDesc
        {
            public IntPtr RootSignature;
            public IntPtr Code;
            public nuint CodeSize;
            public uint NodeMask;
            public IntPtr Cached;
            public nuint CachedSize;
            public int Flags;
        }   // end: ComputePsoDesc

        [StructLayout( LayoutKind.Sequential )]
        struct Barrier
        {
            public int Type;
            public int Flags;
            public IntPtr Resource;
            public uint Subresource;
            public int Before;
            public int After;
        }   // end: Barrier

        [StructLayout( LayoutKind.Sequential )]
        struct Range
        {
            public nuint Begin;
            public nuint End;
        }   // end: Range

        /// <summary>the sizes the C headers give on x64, in the order of Sizes( )</summary>
        public static readonly int[ ] HeaderSizes = { 20, 56, 16, 56, 32, 16 };

        /// <summary>
        /// the sizes of the structures here: heap properties, resource, queue, compute pipeline, barrier, range
        /// </summary>
        public static int[ ] Sizes( ) => new[ ] { sizeof( HeapProperties ), sizeof( ResourceDesc ), sizeof( QueueDesc ), sizeof( ComputePsoDesc ), sizeof( Barrier ), sizeof( Range ) };

        /// <summary>
        /// null if every structure has the size of the C header, else a line that names them; nothing runs then
        /// </summary>
        public static string? LayoutProblem( )
        {
            int[ ] own = Sizes( );
            if ( own.SequenceEqual( HeaderSizes ) )
                return ( null );
            return ( $"the structures do not match the C headers: sizes {string.Join( ", ", own )}, expected {string.Join( ", ", HeaderSizes )}" );

        }   // end: string? LayoutProblem

        [DllImport( "d3d12.dll" )]
        static extern int D3D12CreateDevice( IntPtr adapter, int minimumLevel, Guid* riid, IntPtr* device );

        [DllImport( "dxgi.dll" )]
        static extern int CreateDXGIFactory1( Guid* riid, IntPtr* factory );

        // ---------------------------------------------     the shader

        /// <summary>the five forms in the order of the menu</summary>
        public static readonly ShaderForm[ ] Forms =
        {
            new ShaderForm( "fxc cs_5_1 without precise ( DXBC )", "fxc.exe", "cs_5_1", false, null ),
            new ShaderForm( "fxc cs_5_1 with precise ( DXBC )", "fxc.exe", "cs_5_1", true, null ),
            new ShaderForm( "dxc cs_6_0 without precise ( DXIL )", "dxc.exe", "cs_6_0", false, null ),
            new ShaderForm( "dxc cs_6_0 with precise ( DXIL )", "dxc.exe", "cs_6_0", true, null ),
            new ShaderForm( "dxc cs_6_0 with -Gis ( DXIL )", "dxc.exe", "cs_6_0", false, "-Gis" ),
        };

        /// <summary>
        /// the shader for Direct3D 12: the root signature as attribute; N as root constant ( parameter 0 ), X as SRV ( 1 ),
        /// Y as UAV ( 2 )
        /// </summary>
        public static string Source( bool precise )
        {
            string work = precise ? "{ precise float r = 1.1f * X[ id.x ] + 0.3f; Y[ id.x ] = r; }" : "Y[ id.x ] = 1.1f * X[ id.x ] + 0.3f;";
            return ( "// Windows-Hello-Demo, chapter 12 with Direct3D 12: y = 1.1 * x + 0.3\n" +
                "cbuffer Length : register( b0 ) { uint N; };\n" +
                "StructuredBuffer<float> X : register( t0 );\n" +
                "RWStructuredBuffer<float> Y : register( u0 );\n" +
                "\n" +
                "[RootSignature( \"RootConstants( num32BitConstants = 1, b0 ), SRV( t0 ), UAV( u0 )\" )]\n" +
                "[numthreads( 64, 1, 1 )]\n" +
                "void main( uint3 id : SV_DispatchThreadID )\n" +
                "{\n" +
                "    if ( id.x < N )\n" +
                "        " + work + "\n" +
                "}\n" );

        }   // end: string Source

        /// <summary>
        /// the arithmetic lines of a listing: mad, mul, add of fxc, fmul, fadd and the tertiary operations ( fma, mad ) of dxc
        /// </summary>
        public static List<string> Instructions( string listing )
        {
            Regex arithmetic = new Regex( @"^(mad|mul|add)\b|=\s*(fmul|fadd)\b|@dx\.op\.tertiary" );
            return ( listing.Split( '\n' ).Select( l => l.Trim( ) ).Where( l => arithmetic.IsMatch( l ) ).ToList( ) );

        }   // end: List<string> Instructions

        /// <summary>
        /// whether the compiled shader carries its root signature ( part RTS0 of the container )
        /// </summary>
        public static bool HasRootSignature( byte[ ] bytes ) => ShaderCheck.Parts( bytes )?.Any( p => p.StartsWith( "RTS0 ", StringComparison.Ordinal ) ) == true;

        /// <summary>
        /// what precise does on one device: compares the DXBC with precise and the DXIL with precise
        /// </summary>
        public static string Finding( Comparison dxbcPrecise, Comparison dxilPrecise )
        {
            bool dxbcTwice = dxbcPrecise.Neither == 0 && dxbcPrecise.TwoRoundings == dxbcPrecise.Count;
            bool dxilTwice = dxilPrecise.Neither == 0 && dxilPrecise.TwoRoundings == dxilPrecise.Count;
            bool dxilFused = dxilPrecise.Neither == 0 && dxilPrecise.Fused == dxilPrecise.Count;
            if ( dxbcPrecise.WaysDiffer == 0 || dxilPrecise.WaysDiffer == 0 )
                return ( "precise: the two ways never differ for these values, so this tells nothing" );
            if ( dxbcTwice && dxilTwice )
                return ( "precise holds in DXBC and in DXIL: multiply and add apart" );
            if ( dxbcTwice && dxilFused )
                return ( "precise holds in DXBC, but NOT in DXIL: this driver fuses the DXIL even with precise" );
            return ( $"precise: DXBC {ShaderCheck.Verdict( dxbcPrecise )}; DXIL {ShaderCheck.Verdict( dxilPrecise )}" );

        }   // end: string Finding

        /// <summary>
        /// the last line of the menu item: for each DXIL form whether dxc wrote fmul and fadd with a flag that allows fusing
        /// ( "fast", or "contract" alone ), read from its listing ( one listing per form in the order of Forms, null if there
        /// is none ); a form without listing or without such a line is "not seen"
        /// </summary>
        public static string DxilLine( string?[ ] listings )
        {
            Regex multiplyAdd = new Regex( @"=\s*(fmul|fadd)\b" );
            Func<string, bool> fuses = l => l.Contains( " fast " ) || l.Contains( " contract " );   // both let LLVM fuse
            List<string> parts = new List<string>( );
            for ( int i = 0; i < Forms.Length; i++ )
            {   // one DXIL form
                if ( Forms[ i ].Tool != "dxc.exe" )
                    continue;
                string? listing = i < listings.Length ? listings[ i ] : null;
                List<string> lines = listing == null ? new List<string>( ) : Instructions( listing ).Where( l => multiplyAdd.IsMatch( l ) ).ToList( );
                int allow = lines.Count( fuses );
                List<string> kinds = new List<string>( );
                if ( lines.Any( l => l.Contains( " fast " ) ) )
                    kinds.Add( "\"fast\"" );
                if ( lines.Any( l => l.Contains( " contract " ) && !l.Contains( " fast " ) ) )
                    kinds.Add( "\"contract\"" );
                string flag = string.Join( " and ", kinds );
                string what = lines.Count == 0 ? "not seen"
                    : allow == lines.Count ? "with " + flag
                    : allow > 0 ? "partly with " + flag
                    : "without \"fast\" or \"contract\"";
                string name = Forms[ i ].Name.Replace( "dxc cs_6_0 ", "" ).Replace( " ( DXIL )", "" );
                parts.Add( $"{name} {what}" );
            }   // end: one DXIL form
            return ( "  dxc writes fmul and fadd: " + string.Join( ", ", parts ) + "; whether the driver fuses them is its own choice." );

        }   // end: string DxilLine

        // ---------------------------------------------     Direct3D 12

        /// <summary>
        /// the graphics cards ( EnumAdapters1, software adapters skipped ) and WARP ( EnumWarpAdapter ), each with its name;
        /// the caller releases every adapter
        /// </summary>
        public static List<( string Name, IntPtr Adapter )> Adapters( )
        {
            List<( string, IntPtr )> list = new List<( string, IntPtr )>( );
            IntPtr factory = IntPtr.Zero;
            Guid g = IID_Factory4;
            Check( "CreateDXGIFactory1", CreateDXGIFactory1( &g, &factory ) );
            try
            {
                for ( uint i = 0; i < 16; i++ )
                {   // graphics cards
                    IntPtr a = IntPtr.Zero;
                    if ( ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, IntPtr*, int> ) Function( factory, FactoryEnumAdapters1 ) )( factory, i, &a ) < 0 )
                        break;   // DXGI_ERROR_NOT_FOUND after the last one
                    ( string name, uint flags ) = DescribeOrRelease( a );
                    if ( ( flags & SoftwareAdapter ) != 0 )
                    {   // software: comes as WARP below
                        Release( a );
                        continue;
                    }   // end: software
                    list.Add( ( "graphics card " + name, a ) );
                }   // end: graphics cards
                IntPtr w = IntPtr.Zero;
                g = IID_Adapter1;
                Check( "EnumWarpAdapter", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, Guid*, IntPtr*, int> ) Function( factory, FactoryEnumWarpAdapter ) )( factory, &g, &w ) );
                list.Add( ( "WARP " + DescribeOrRelease( w ).Item1, w ) );
            }
            catch
            {   // nothing half: release what was found
                foreach ( ( string _, IntPtr a ) in list )
                    Release( a );
                throw;
            }   // end: nothing half
            finally
            {
                Release( factory );
            }
            return ( list );

        }   // end: List<( string Name, IntPtr Adapter )> Adapters

        /// <summary>
        /// name and flags of an adapter ( DXGI_ADAPTER_DESC1: Description 256 bytes, 4 x UINT, 3 x SIZE_T, LUID, then Flags at 304 )
        /// </summary>
        static ( string, uint ) Describe( IntPtr adapter )
        {
            byte* desc = stackalloc byte[ 512 ];
            Check( "GetDesc1", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, byte*, int> ) Function( adapter, AdapterGetDesc1 ) )( adapter, desc ) );
            return ( new string( ( char* ) desc ).TrimEnd( ), *( uint* ) ( desc + 304 ) );

        }   // end: ( string, uint ) Describe

        /// <summary>
        /// as Describe; when it fails, the adapter is released here, because it is not yet in the list that the caller releases
        /// ( since 0.2.1; before, such an adapter stayed )
        /// </summary>
        static ( string, uint ) DescribeOrRelease( IntPtr adapter )
        {
            try
            {
                return ( Describe( adapter ) );
            }
            catch
            {   // not in the list yet
                Release( adapter );
                throw;
            }   // end: not in the list yet

        }   // end: ( string, uint ) DescribeOrRelease

        /// <summary>
        /// Runs a compiled shader with its root signature on WARP or on the first graphics card over the inputs and gives the
        /// results; throws with the name of the step that failed ( HRESULT ).
        /// </summary>
        public static float[ ] Execute( bool warp, byte[ ] shader, float[ ] x )
        {
            List<( string Name, IntPtr Adapter )> all = Adapters( );
            try
            {
                ( string _, IntPtr adapter ) = warp ? all[ all.Count - 1 ] : all.Count > 1 ? all[ 0 ] : throw new InvalidOperationException( "no graphics card besides WARP" );
                return ( ExecuteOn( adapter, shader, x ) );
            }
            finally
            {
                foreach ( ( string _, IntPtr a ) in all )
                    Release( a );
            }

        }   // end: float[ ] Execute

        /// <summary>
        /// one run on an adapter: device, root signature and pipeline from the shader, three buffers ( X in the upload heap,
        /// Y in the default heap with unordered access, readback ), a compute list with dispatch, a barrier from unordered access
        /// to copy source, the copy, a fence; throws at every error, refuses if the structures do not match the headers
        /// </summary>
        static float[ ] ExecuteOn( IntPtr adapter, byte[ ] shader, float[ ] x )
        {
            string? problem = LayoutProblem( );
            if ( problem != null )
                throw new InvalidOperationException( problem );
            IntPtr device = IntPtr.Zero, rs = IntPtr.Zero, pso = IntPtr.Zero, queue = IntPtr.Zero, allocator = IntPtr.Zero, list = IntPtr.Zero;
            IntPtr bx = IntPtr.Zero, by = IntPtr.Zero, rb = IntPtr.Zero, fence = IntPtr.Zero;
            try
            {
                Guid g = IID_Device;
                Check( "D3D12CreateDevice", D3D12CreateDevice( adapter, MinimumLevel, &g, &device ) );
                fixed ( byte* p = shader )
                {   // root signature and pipeline from the shader
                    g = IID_RootSignature;
                    Check( "CreateRootSignature", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, void*, nuint, Guid*, IntPtr*, int> ) Function( device, DeviceCreateRootSignature ) )( device, 0, p, ( nuint ) shader.Length, &g, &rs ) );
                    ComputePsoDesc d = new ComputePsoDesc { RootSignature = rs, Code = ( IntPtr ) p, CodeSize = ( nuint ) shader.Length };
                    g = IID_Pso;
                    Check( "CreateComputePipelineState", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, ComputePsoDesc*, Guid*, IntPtr*, int> ) Function( device, DeviceCreateComputePipelineState ) )( device, &d, &g, &pso ) );
                }   // end: root signature and pipeline
                QueueDesc q = new QueueDesc { Type = Compute };
                g = IID_Queue;
                Check( "CreateCommandQueue", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, QueueDesc*, Guid*, IntPtr*, int> ) Function( device, DeviceCreateCommandQueue ) )( device, &q, &g, &queue ) );
                g = IID_Allocator;
                Check( "CreateCommandAllocator", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, int, Guid*, IntPtr*, int> ) Function( device, DeviceCreateCommandAllocator ) )( device, Compute, &g, &allocator ) );
                g = IID_List;
                Check( "CreateCommandList", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, int, IntPtr, IntPtr, Guid*, IntPtr*, int> ) Function( device, DeviceCreateCommandList ) )( device, 0, Compute, allocator, pso, &g, &list ) );

                ulong bytes = ( ulong ) x.Length * 4;
                bx = Buffer( device, 2, bytes, 0, 0xAC3 );     // upload heap, GENERIC_READ
                by = Buffer( device, 1, bytes, 4, 0 );         // default heap, ALLOW_UNORDERED_ACCESS, COMMON
                rb = Buffer( device, 3, bytes, 0, 0x400 );     // readback heap, COPY_DEST
                void* data;
                Range none = new Range( );                     // the CPU reads nothing of X
                Check( "Map X", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, Range*, void**, int> ) Function( bx, ResourceMap ) )( bx, 0, &none, &data ) );
                x.AsSpan( ).CopyTo( new Span<float>( data, x.Length ) );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, Range*, void> ) Function( bx, ResourceUnmap ) )( bx, 0, null );

                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, void> ) Function( list, ListSetComputeRootSignature ) )( list, rs );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, uint, uint, void> ) Function( list, ListSetComputeRoot32BitConstant ) )( list, 0, ( uint ) x.Length, 0 );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, ulong, void> ) Function( list, ListSetComputeRootShaderResourceView ) )( list, 1, Address( bx ) );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, ulong, void> ) Function( list, ListSetComputeRootUnorderedAccessView ) )( list, 2, Address( by ) );
                uint groups = ( uint ) ( ( x.Length + 63 ) / 64 );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, uint, uint, void> ) Function( list, ListDispatch ) )( list, groups, 1, 1 );
                Barrier b = new Barrier { Type = 0, Resource = by, Subresource = 0xFFFFFFFF, Before = 8, After = 0x800 };   // transition: UNORDERED_ACCESS to COPY_SOURCE
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, Barrier*, void> ) Function( list, ListResourceBarrier ) )( list, 1, &b );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, IntPtr, void> ) Function( list, ListCopyResource ) )( list, rb, by );
                Check( "Close", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, int> ) Function( list, ListClose ) )( list ) );

                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, IntPtr*, void> ) Function( queue, QueueExecuteCommandLists ) )( queue, 1, &list );
                g = IID_Fence;
                Check( "CreateFence", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, ulong, int, Guid*, IntPtr*, int> ) Function( device, DeviceCreateFence ) )( device, 0, 0, &g, &fence ) );
                Check( "Signal", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, IntPtr, ulong, int> ) Function( queue, QueueSignal ) )( queue, fence, 1 ) );
                // without an event SetEventOnCompletion waits itself until the fence has the value
                Check( "SetEventOnCompletion", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, ulong, IntPtr, int> ) Function( fence, FenceSetEventOnCompletion ) )( fence, 1, IntPtr.Zero ) );
                Check( "GetDeviceRemovedReason", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, int> ) Function( device, DeviceGetDeviceRemovedReason ) )( device ) );

                float[ ] y = new float[ x.Length ];
                Check( "Map readback", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, Range*, void**, int> ) Function( rb, ResourceMap ) )( rb, 0, null, &data ) );
                new ReadOnlySpan<float>( data, x.Length ).CopyTo( y );
                ( ( delegate* unmanaged[ Stdcall ]<IntPtr, uint, Range*, void> ) Function( rb, ResourceUnmap ) )( rb, 0, &none );   // the CPU wrote nothing
                return ( y );
            }
            finally
            {
                foreach ( IntPtr o in new[ ] { fence, rb, by, bx, list, allocator, queue, pso, rs, device } )
                    Release( o );
            }

        }   // end: float[ ] ExecuteOn

        /// <summary>
        /// a buffer in its own heap ( CreateCommittedResource ): heap type, size, flags, first state
        /// </summary>
        static IntPtr Buffer( IntPtr device, int heap, ulong bytes, int flags, int state )
        {
            HeapProperties h = new HeapProperties { Type = heap };
            ResourceDesc d = new ResourceDesc { Dimension = 1, Width = bytes, Height = 1, DepthOrArraySize = 1, MipLevels = 1, SampleCount = 1, Layout = 1, Flags = flags };   // buffer, row major
            Guid g = IID_Resource;
            IntPtr r = IntPtr.Zero;
            Check( $"CreateCommittedResource ( heap {heap} )", ( ( delegate* unmanaged[ Stdcall ]<IntPtr, HeapProperties*, int, ResourceDesc*, int, IntPtr, Guid*, IntPtr*, int> ) Function( device, DeviceCreateCommittedResource ) )( device, &h, 0, &d, state, IntPtr.Zero, &g, &r ) );
            return ( r );

        }   // end: IntPtr Buffer

        static ulong Address( IntPtr resource ) => ( ( delegate* unmanaged[ Stdcall ]<IntPtr, ulong> ) Function( resource, ResourceGetGPUVirtualAddress ) )( resource );

        static void* Function( IntPtr instance, int index ) => ( *( void*** ) instance )[ index ];

        /// <summary>
        /// releases a COM object ( an adapter of Adapters, too ); nothing for null
        /// </summary>
        public static void Release( IntPtr instance )
        {
            if ( instance != IntPtr.Zero )
                Marshal.Release( instance );

        }   // end: void Release

        static void Check( string step, int hr )
        {
            if ( hr < 0 )
                throw new InvalidOperationException( $"{step} failed ( 0x{hr:X8} )" );

        }   // end: void Check

        // ---------------------------------------------     the menu item

        /// <summary>
        /// Menu item 4 of chapter 12: the five forms compiled ( container, root signature, arithmetic lines of the listing ),
        /// each run on every adapter over ShaderCheck.Count values and compared with the CPU, and per adapter what precise does.
        /// Refuses to run when the structures do not match the headers. Never throws.
        /// </summary>
        public static List<string> RunAll( string folder )
        {
            List<string> words = new List<string>( );
            List<( string Name, IntPtr Adapter )> adapters = new List<( string, IntPtr )>( );
            try
            {
                string? problem = LayoutProblem( );
                if ( problem != null )
                {   // nothing runs
                    words.Add( "Direct3D 12 not run: " + problem );
                    return ( words );
                }   // end: nothing runs
                words.Add( $"Direct3D 12: the shader in {Forms.Length} forms, sizes of the structures as in the C headers ( {string.Join( ", ", HeaderSizes )} ):" );
                List<( ShaderForm Form, byte[ ] Bytes )> shaders = new List<( ShaderForm, byte[ ] )>( );
                string?[ ] listings = new string?[ Forms.Length ];
                for ( int i = 0; i < Forms.Length; i++ )
                {   // compile one form
                    ShaderForm f = Forms[ i ];
                    CompileResult r = ShaderCheck.Compile( f.Tool, Source( f.Precise ), f.Profile, folder, "d3d12-" + i, f.Switch, true );
                    if ( !r.Ok )
                    {   // this form fails, the others go on
                        words.Add( $"  {f.Name}: not compiled, exit code {ShaderCheck.ExitText( r.ExitCode )}: {r.Message}" );
                        continue;
                    }   // end: this form fails
                    listings[ i ] = r.Listing;
                    bool root = HasRootSignature( r.Bytes! );
                    string lines = r.Listing == null ? "no listing" : string.Join( " ; ", Instructions( r.Listing ) );
                    words.Add( $"  {f.Name}: {r.Bytes!.Length} bytes, root signature {( root ? "in the shader" : "MISSING" )}; {lines}" );
                    if ( root )
                        shaders.Add( ( f, r.Bytes! ) );
                }   // end: compile one form
                float[ ] x = ShaderCheck.Inputs( ShaderCheck.Count );
                adapters = Adapters( );
                foreach ( ( string name, IntPtr adapter ) in adapters )
                {   // one adapter
                    words.Add( $"  {name}, {ShaderCheck.Count} values:" );
                    Dictionary<ShaderForm, Comparison> seen = new Dictionary<ShaderForm, Comparison>( );
                    foreach ( ( ShaderForm f, byte[ ] bytes ) in shaders )
                    {   // one form
                        try
                        {
                            Stopwatch watch = Stopwatch.StartNew( );
                            Comparison c = ShaderCheck.Compare( x, ExecuteOn( adapter, bytes, x ) );
                            seen[ f ] = c;
                            words.Add( $"    {f.Name}: equal to two roundings {c.TwoRoundings}, to one rounding {c.Fused}, to neither {c.Neither} ( {watch.ElapsedMilliseconds} ms ): {ShaderCheck.Verdict( c )}" );
                            if ( c.FirstNeither != null )
                                words.Add( "      first value that matches neither: " + c.FirstNeither );
                        }
                        catch ( Exception error )
                        {   // this form fails here, the others run
                            words.Add( $"    {f.Name}: " + error.Message );
                        }   // end: this form fails here
                    }   // end: one form
                    if ( seen.TryGetValue( Forms[ 1 ], out Comparison? dxbc ) && seen.TryGetValue( Forms[ 3 ], out Comparison? dxil ) )
                        words.Add( "    " + Finding( dxbc, dxil ) );
                }   // end: one adapter
                words.Add( DxilLine( listings ) );
            }
            catch ( Exception error )
            {   // the demo goes on
                words.Add( "Error: " + error.Message );
            }   // end: the demo goes on
            finally
            {
                foreach ( ( string _, IntPtr a ) in adapters )
                    Release( a );
            }
            return ( words );

        }   // end: List<string> RunAll

    }   // end: D3D12Check

}   // end: namespace WindowsHelloDemo

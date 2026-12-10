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
using System.Windows.Automation;

namespace WindowsHelloDemo
{
    /// <summary>
    /// one element of the tree as UI automation shows it: depth below the window, control type, name, automation id,
    /// access key and whether it can take the keyboard focus
    /// </summary>
    public sealed record UiNode( int Depth, string Type, string Name, string Id, string AccessKey, bool Focusable );

    /// <summary>
    /// Chapter 10: the window as a screen reader or a test program sees it, through UI automation; the same as 'inspect.exe'
    /// of the Windows SDK ( the tree ) and 'accevent.exe' ( the events ), but in words and only for the window of this
    /// program. Read reads the control view ( the view inspect shows first ), Findings names what a screen reader cannot
    /// tell the user: an element that can be used but has no name, an automation id used twice, a menu item without an
    /// access key. RecordFocus records for a while where the keyboard focus goes inside one program, one line per change as
    /// it arrives; events of other programs are only counted, not named.
    /// Measured ( 10.12.26, LAPTOP25, journal Kapitel 10, FokusProbe ): in the process of the demo UI automation delivers
    /// every focus event twice to every handler ( the same element, thread and data, 0 to 2 ms apart; whether UI automation
    /// or WPF moved the focus, with one or two handlers ), also the events of another program; a handler in another process
    /// got them once, also with a window of its own. Why, was not examined. When the focus comes back from another window,
    /// WPF first names the element that had the focus before, then the new one, and the second delivery repeats both
    /// ( C, A, C, A ); when the active window changes, one more event arrives about 10 ms later through the bridge of the
    /// old MSAA events ( object id -4 ). RecordFocus therefore leaves out an element that arrived less than 50 ms before.
    /// WPF names the access key of a top menu "Alt+F", of an item in a submenu only "F".
    /// Read and RecordFocus must not run on the thread of the window they look at: UI automation asks that window for
    /// every property, and its thread would wait for itself.
    /// created on: 10.12.26
    /// last edit: 10.12.26
    /// </summary>
    public static class UiTree
    {
        /// <summary>version of the class</summary>
        public static readonly string version = "0.1.2";

        /// <summary>names are cut after this many characters ( the text of the window grows while it is read )</summary>
        public const int MaxName = 40;

        /// <summary>the reading stops after this many elements</summary>
        public const int MaxNodes = 2000;

        /// <summary>
        /// the same element arriving again within this many ms is a second delivery, not a change ( measured: 0 to 2 ms for
        /// the second delivery, about 10 ms for the event through the MSAA bridge; a real change away and back takes longer )
        /// </summary>
        public const int Repeat = 50;

        /// <summary>control types a user works with; such an element needs a name</summary>
        static readonly HashSet<string> usable = new HashSet<string>( StringComparer.Ordinal )
        {
            "Button", "MenuItem", "Edit", "CheckBox", "RadioButton", "ComboBox", "ListItem", "TabItem", "Hyperlink",
            "Slider", "SplitButton", "TreeItem", "Spinner"
        };

        /// <summary>
        /// reads the control view below the element ( the element itself first, depth 0 ), depth first, at most MaxNodes;
        /// an element that disappears while it is read is left out
        /// </summary>
        public static List<UiNode> Read( AutomationElement root )
        {
            List<UiNode> nodes = new List<UiNode>( );
            Walk( root, 0, nodes );
            return ( nodes );

        }   // end: List<UiNode> Read

        static void Walk( AutomationElement element, int depth, List<UiNode> nodes )
        {
            if ( nodes.Count >= MaxNodes )
                return;
            try
            {
                nodes.Add( Node( element, depth ) );
            }
            catch ( ElementNotAvailableException )
            {   // gone while reading: left out with its children
                return;
            }   // end: gone while reading
            AutomationElement? child = TreeWalker.ControlViewWalker.GetFirstChild( element );
            while ( child != null && nodes.Count < MaxNodes )
            {   // every child
                Walk( child, depth + 1, nodes );
                try
                {
                    child = TreeWalker.ControlViewWalker.GetNextSibling( child );
                }
                catch ( ElementNotAvailableException )
                {   // the rest of this level is gone
                    child = null;
                }   // end: the rest of this level is gone
            }   // end: every child

        }   // end: void Walk

        /// <summary>
        /// the values of one element
        /// </summary>
        public static UiNode Node( AutomationElement element, int depth )
        {
            AutomationElement.AutomationElementInformation current = element.Current;
            string type = current.ControlType.ProgrammaticName;
            if ( type.StartsWith( "ControlType." ) )
                type = type.Substring( "ControlType.".Length );
            return ( new UiNode( depth, type, current.Name ?? "", current.AutomationId ?? "", current.AccessKey ?? "",
                current.IsKeyboardFocusable ) );

        }   // end: UiNode Node

        /// <summary>
        /// one line for an element: indented by its depth, type, name in quotes ( cut, line breaks as spaces ), id, key
        /// </summary>
        public static string Line( UiNode node )
        {
            string line = new string( ' ', 2 * node.Depth ) + $"{node.Type} \"{Short( node.Name )}\"";
            if ( node.Id.Length > 0 )
                line += " id=" + node.Id;
            if ( node.AccessKey.Length > 0 )
                line += " key=" + node.AccessKey;
            if ( node.Focusable )
                line += " focusable";
            return ( line );

        }   // end: string Line

        /// <summary>
        /// the name on one line and at most MaxName characters, "…" when cut
        /// </summary>
        public static string Short( string name )
        {
            string one = name.Replace( "\r", "" ).Replace( '\n', ' ' ).Trim( );
            return ( one.Length > MaxName ? one.Substring( 0, MaxName ) + "…" : one );

        }   // end: string Short

        /// <summary>
        /// what a screen reader cannot tell the user, one line per finding
        /// </summary>
        public static List<string> Findings( IReadOnlyList<UiNode> nodes )
        {
            List<string> findings = new List<string>( );
            foreach ( UiNode node in nodes )
            {   // every element
                if ( ( usable.Contains( node.Type ) || node.Focusable ) && node.Name.Trim( ).Length == 0 )
                    findings.Add( $"no name: {node.Type}{( node.Id.Length > 0 ? " id=" + node.Id : "" )} can be used, but a screen reader can only say '{node.Type}'." );
                if ( node.Type == "MenuItem" && node.AccessKey.Length == 0 )
                    findings.Add( $"no access key: menu item \"{Short( node.Name )}\" can only be reached with the arrow keys." );
            }   // end: every element
            foreach ( IGrouping<string, UiNode> same in nodes.Where( n => n.Id.Length > 0 ).GroupBy( n => n.Id, StringComparer.Ordinal ) )
            {   // automation ids used more than once
                if ( same.Count( ) > 1 )
                    findings.Add( $"same id: {same.Count( )} elements have the automation id '{same.Key}'; a test program finds only the first." );
            }   // end: automation ids used more than once
            return ( findings );

        }   // end: List<string> Findings

        /// <summary>
        /// the tree in words: one line per element, then the findings and a result line
        /// </summary>
        public static List<string> Describe( IReadOnlyList<UiNode> nodes )
        {
            List<string> words = new List<string>( );
            words.Add( "Element tree ( control view of UI automation, as inspect shows it ):" );
            foreach ( UiNode node in nodes )
                words.Add( "    " + Line( node ) );
            List<string> findings = Findings( nodes );
            foreach ( string finding in findings )
                words.Add( "  " + finding );
            string cut = nodes.Count >= MaxNodes ? $", stopped after {MaxNodes}" : "";
            words.Add( $"Result: {nodes.Count} element{( nodes.Count == 1 ? "" : "s" )}{cut}, {( findings.Count == 0 ? "no finding" : findings.Count == 1 ? "1 finding" : findings.Count + " findings" )}." );
            return ( words );

        }   // end: List<string> Describe

        /// <summary>
        /// records where the keyboard focus goes for the given time ( or until stop ), one line per change inside the
        /// program with the process id; an event for an element that arrived less than Repeat ms before is counted, but not
        /// shown ( a second delivery, see above ); events of other programs are only counted
        /// </summary>
        public static async Task<List<string>> RecordFocus( int processId, TimeSpan time, CancellationToken stop )
        {
            List<string> lines = new List<string>( );
            object gate = new object( );
            int others = 0;
            int events = 0;
            Dictionary<string, long> seen = new Dictionary<string, long>( );   // runtime id -> time it last arrived, in ms
            Stopwatch watch = Stopwatch.StartNew( );
            AutomationFocusChangedEventHandler handler = ( sender, e ) =>
            {
                try
                {
                    if ( sender is not AutomationElement element )
                        return;
                    if ( element.Current.ProcessId != processId )
                    {   // another program: only counted
                        Interlocked.Increment( ref others );
                        return;
                    }   // end: another program
                    string id = string.Join( ".", element.GetRuntimeId( ) );
                    string line = $"{watch.Elapsed.TotalSeconds,5:F1} s  {Line( Node( element, 0 ) )}";
                    lock ( gate )
                    {   // one line per change
                        events++;
                        long now = watch.ElapsedMilliseconds;
                        bool again = seen.TryGetValue( id, out long before ) && now - before < Repeat;
                        seen[ id ] = now;
                        if ( !again )
                            lines.Add( line );
                    }   // end: one line per change
                }
                catch ( ElementNotAvailableException )
                {   // gone before it was read: not counted
                }   // end: gone before it was read
            };
            await Task.Run( ( ) => Automation.AddAutomationFocusChangedEventHandler( handler ) );
            watch.Restart( );   // the time counts while events can arrive ( with adding and removing, 10 s showed as 12 s, measured )
            TimeSpan recorded = TimeSpan.Zero;
            try
            {
                await Task.Delay( time, stop );
            }
            catch ( OperationCanceledException )
            {   // stopped early: what was recorded is still shown
            }   // end: stopped early
            finally
            {
                recorded = watch.Elapsed;
                await Task.Run( ( ) => Automation.RemoveAutomationFocusChangedEventHandler( handler ) );
            }
            List<string> words = new List<string>( );
            int count, received, elsewhere;
            lock ( gate )
            {   // copy under the lock: a late event may still arrive
                words.AddRange( lines.Select( l => "    " + l ) );
                count = lines.Count;
                received = events;
                elsewhere = others;
            }   // end: copy under the lock
            string how = received == count ? ""
                : received == 2 * count ? $" ( {received} events: each arrived twice )"
                : $" ( {received} events )";
            words.Add( $"Result: {count} focus change{( count == 1 ? "" : "s" )} in this program{how} in {recorded.TotalSeconds:F0} s, {elsewhere} in other programs ( not named )." );
            return ( words );

        }   // end: Task<List<string>> RecordFocus

    }   // end: UiTree

}   // end: namespace WindowsHelloDemo

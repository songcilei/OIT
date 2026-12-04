using System;
using System.Collections.Generic;
using System.Linq;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    public sealed partial class SceneSopWindow
    {
        static readonly string[] MetaOutputs={"Iteration · int","Count · int","Value · int"};
        // Canvas convention: -1 = main output, -2 = card body, -3..-5 = counter outputs.
        static int OutSlot(LoopParameter p) => -2-(int)p;
        static LoopParameter Metadata(int output) => (LoopParameter)(-2-output);
        static bool CounterIndex(SopNode n,int slot,out int index)
        {
            index=slot-n.Ports;
            return index>=0 && index<n.CounterInputs.Length;
        }
        static void BindCounter(SopNode n,CounterInput input,SopNode begin,LoopParameter output)
        {
            var list=(n.counterWires??Array.Empty<CounterWire>()).Where(w=>w!=null && w.input!=input).ToList();
            if(begin!=null) list.Add(new CounterWire{beginId=begin.id,output=output,input=input});
            n.counterWires=list.ToArray();
        }
        internal override bool AcceptsWire(int dst,int slot,int src,int output)
        {
            if(output==-1) return Accepts(dst,slot,src);
            return output>=-5 && output<=-3 && graph.nodes[src].op==SopOp.ForEachBegin && CounterIndex(graph.nodes[dst],slot,out _);
        }
        internal override void ConnectWire(int dst,int slot,int src,int output)
        {
            if(!AcceptsWire(dst,slot,src,output)) return;
            if(output==-1) {SetInput(dst,slot,src);return;}
            var n=graph.nodes[dst]; var key=n.CounterInputs[slot-n.Ports];
            Edit("Wire loop counter",()=>BindCounter(n,key,graph.nodes[src],Metadata(output)));
        }
        static void DescribeCounters(CanvasNode card,SopNode n,Dictionary<string,int> ids)
        {
            if(n.op==SopOp.ForEachBegin) card.extraOutputs=MetaOutputs;
            var target=n.CounterInputs; if(target.Length==0) return;
            int offset=card.inputs.Length; Array.Resize(ref card.inputs,offset+target.Length);Array.Resize(ref card.sources,card.inputs.Length);
            card.sourceSlots=Enumerable.Repeat(-1,card.inputs.Length).ToArray();
            for(int i=0;i<target.Length;i++)
            {
                var wire=n.counterWires?.FirstOrDefault(w=>w!=null && w.input==target[i]);
                int slot=offset+i;card.inputs[slot]="Int: "+target[i];card.sources[slot]=-1;
                if(wire!=null && wire.beginId!=null && ids.TryGetValue(wire.beginId,out int src))
                {card.sources[slot]=src;card.sourceSlots[slot]=OutSlot(wire.output);}
            }
        }
        internal override void Regions(List<CanvasNode> cards,List<CanvasRegion> regions)
        {
            if(!graph) return;
            bool loops=graph.nodes.Any(n=>n.op==SopOp.ForEachEnd);
            if(!loops && (graph.groups==null || graph.groups.Count==0)) return;
            var ids=graph.nodes.Select((n,i)=>(n.id,i)).ToDictionary(k=>k.id,k=>k.i);
            if(graph.groups!=null) foreach(var group in graph.groups) {
                var members=group.members.Where(ids.ContainsKey).Select(id=>ids[id]).ToArray();
                if(members.Length!=0)regions.Add(new CanvasRegion(members,group.title,true));
            }
            if(!loops)return;
            var children=new List<int>[cards.Count];
            for(int i=0;i<cards.Count;i++) foreach(int src in cards[i].sources) if(src>=0)
                (children[src]??(children[src]=new List<int>())).Add(i);
            for(int e=0;e<cards.Count;e++)
            {
                var end=graph.nodes[e]; if(end.op!=SopOp.ForEachEnd || end.beginId==null || !ids.TryGetValue(end.beginId,out int b)) continue;
                var ancestors=new HashSet<int>();var todo=new Stack<int>(); todo.Push(e);
                while(todo.Count>0){int i=todo.Pop();if(!ancestors.Add(i)||i==b)continue;foreach(int src in cards[i].sources) if(src>=0)todo.Push(src);}
                var members=new List<int>{b};var seen=new HashSet<int>{b};todo.Push(b);
                while(todo.Count>0){int i=todo.Pop();if(i==e||children[i]==null)continue;foreach(int child in children[i])
                    if(ancestors.Contains(child)&&seen.Add(child)){members.Add(child);todo.Push(child);}}
                if(!seen.Contains(e)) members.Add(e); regions.Add(new CanvasRegion(members.ToArray(),"ForEach  /  " + cards[b].title));
            }
        }
        // Drag a counter to empty canvas: search compatible node/parameter pairs.
        // Reverse direction chooses a counter of an existing Begin, not a new disconnected loop.
        void CounterPopup(SopNode origin,int port,Vector2 position,Rect anchor)
        {
            var owner=graph;bool forward=port<0;var choices=new List<SopWireChoice>();
            if(forward)
            {
                foreach(SopOp op in Enum.GetValues(typeof(SopOp))) foreach(var input in new SopNode{op=op}.CounterInputs)
                    choices.Add(new SopWireChoice{op=op,input=(int)input,label=op+" / "+input});
            }
            else foreach(var b in graph.nodes.Where(n=>n.op==SopOp.ForEachBegin)) foreach(var p in new[]{LoopParameter.Iteration,LoopParameter.Count,LoopParameter.Value})
                choices.Add(new SopWireChoice{op=b.op,input=OutSlot(p),sourceId=b.id,label=b.label+" ("+b.id.Substring(0,6)+") / "+p});
            PopupWindow.Show(anchor,new SopCreatePopup(choices,choice=>{
                if(!this || graph!=owner || !graph || !graph.nodes.Contains(origin))return;
                if(forward) Edit("Create SOP with counter",()=>{
                    var added=graph.Add(choice.op,choice.NodeLabel,position);BindCounter(added,(CounterInput)choice.input,origin,Metadata(port));selected=added.id;
                });
                else {
                    int src=graph.nodes.FindIndex(n=>n.id==choice.sourceId),dst=graph.nodes.IndexOf(origin); if(src<0)return;
                    var cards=new List<CanvasNode>();Describe(cards);
                    if(Cycle(cards,src,dst)) {ShowNotification(new GUIContent("Counter connection would create a cycle"));return;}
                    ConnectWire(dst,port,src,choice.input);
                }
            }));
        }
    }
}

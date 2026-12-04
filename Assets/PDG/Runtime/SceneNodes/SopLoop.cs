using System;
using System.Collections.Generic;
using System.Linq;

namespace PdgWorld.Sop
{
    public sealed partial class SopCook
    {
        sealed class LoopPass
        {
            public LoopPass parent;
            public readonly Dictionary<string, Value> cache = new Dictionary<string, Value>();
            public string beginId;
            public int index, count, value;
        }
        LoopPass pass;
        const string Current = "#current";
        readonly Dictionary<string,HashSet<string>> deps=new Dictionary<string,HashSet<string>>();
        readonly HashSet<string> planning=new HashSet<string>();
        readonly Dictionary<string,SopNode> copies=new Dictionary<string,SopNode>();
        public struct FxReading { public UnityEngine.Vector3 translate,rotation,scale; public int iteration; public string beginId; }
        public readonly Dictionary<string,FxReading> fxReadings=new Dictionary<string,FxReading>();
        SopNode Paired(SopNode end)
        {
            if(string.IsNullOrEmpty(end.beginId)||!byId.TryGetValue(end.beginId,out var begin)||begin.op!=SopOp.ForEachBegin)throw new ArgumentException("Missing paired ForEach Begin");return begin;
        }
        SopNode Source(SopNode n)
        {
            var id=n.inputs?.FirstOrDefault();if(string.IsNullOrEmpty(id)||!byId.TryGetValue(id,out var s)||!n.Accepts(0,s.Output))throw SopFault.At(new ArgumentException("Connect geometry to "+n.label),n);return s;
        }
        // Free loop variables determine cache lifetime. An End binds its own frame only;
        // outer references in its body and dependencies of its input remain free.
        HashSet<string> Dependencies(SopNode n)
        {
            if(deps.TryGetValue(n.id,out var d))return d;
            if(!planning.Add(n.id))throw SopFault.At(new ArgumentException("Cycle at "+n.label),n);
            try {
                d=new HashSet<string>();
                if(n.ignored){var src=BypassSource(n);if(src!=null)d.UnionWith(Dependencies(src));}
                else if(n.op==SopOp.ForEachBegin)d.Add(n.id);
                else if(n.op==SopOp.ForEachEnd){var begin=Paired(n);d.UnionWith(Dependencies(Source(n)));
                    bool own=d.Remove(begin.id);own|=d.Remove(Current);
                    if(!own)throw new ArgumentException(d.Count>0?"Body belongs to another loop, not the paired Begin":"Connect body to its paired Begin");
                    d.UnionWith(Dependencies(Source(begin)));
                }else{
                    if(!(n.op==SopOp.GlobalBlackboard && n.board.updateMode==BoardUpdateMode.ManualBake))foreach(var id in n.inputs)if(!string.IsNullOrEmpty(id)&&byId.TryGetValue(id,out var s))d.UnionWith(Dependencies(s));
                    if(n.op==SopOp.GetBlackboard)foreach(var layer in LiveLayerInputs(n))d.UnionWith(Dependencies(layer));
                    if(n.counterWires!=null)foreach(var w in n.counterWires){if(w==null || string.IsNullOrEmpty(w.beginId)|| w.output<LoopParameter.Iteration ||w.output>LoopParameter.Value||Array.IndexOf(n.CounterInputs,w.input)<0)throw new ArgumentException("Invalid counter port: "+n.label);d.Add(w.beginId);}
                    if(n.op==SopOp.Transform){if(n.translateBinding!=LoopParameter.None && !(n.counterWires?.Any(w=>w.input==CounterInput.Translate)??false))d.Add(Current);
                        if(n.fx!=null)foreach(var f in n.fx)if(f!=null&&f.enabled){try{foreach(var alias in f.Compile().sources)d.Add(n.ResolveAlias(alias)??Current);}catch(Exception ex){throw new ArgumentException(n.label+" / "+SopNode.ChannelName(f.channel)+": "+ex.Message,ex);}}}
                }
                deps.Add(n.id,d);return d;
            }catch(Exception e){SopFault.At(e,n);throw;}finally{planning.Remove(n.id);}
        }
        LoopPass Frame(string id)
        {
            for(var s=pass;s!=null;s=s.parent)if(id==null||s.beginId==id)return s;
            throw new ArgumentException(id==null?"Loop expression outside ForEach":"Reference to another loop outside its active scope: "+id);
        }
        Dictionary<string,Value> Cache(SopNode n)
        {
            var d=Dependencies(n); if(d.Count==0)return results;
            foreach(var id in d) Frame(id==Current?null:id);
            for(var s=pass;s!=null;s=s.parent)if(d.Contains(s.beginId)||s==pass&&d.Contains(Current))return s.cache;
            return results;
        }
        static int Number(LoopPass f,LoopParameter p)=>p==LoopParameter.Iteration?f.index:p==LoopParameter.Count?f.count:f.value;
        FxProgram.Resolve resolver;
        SopNode formulaOwner;
        float ResolveNumber(string alias,LoopParameter field)=>Number(Frame(formulaOwner.ResolveAlias(alias)),field);
        SopNode WithCounters(SopNode n)
        {
            bool wired=n.counterWires?.Length>0, fx=n.fx?.Any(f=>f!=null && f.enabled)==true;
            if(!wired&&!fx)return n;
            if(!copies.TryGetValue(n.id,out var copy))copies.Add(n.id,copy=n.CookCopy());
            copy.translate=n.translate;copy.rotation=n.rotation;copy.scale=n.scale;copy.translateBinding=n.translateBinding;
            if(wired)foreach(var w in n.counterWires)copy.ApplyCounter(w.input,Number(Frame(w.beginId),w.output),n);
            if(fx){formulaOwner=n;if(resolver==null)resolver=ResolveNumber;
                if(copy.translateBinding!=LoopParameter.None){copy.translate+=n.bindingMultiplier*Number(Frame(null),copy.translateBinding);copy.translateBinding=LoopParameter.None;}
                foreach(var f in n.fx)if(f!=null&&f.enabled){try {float k=f.Compile().Eval(resolver);
                    int c=f.channel;if(c<0||c>8)throw new ArgumentException("Invalid channel");if(c<3)copy.translate[c]=k;else if(c<6)copy.rotation[c-3]=k;else copy.scale[c-6]=k;
                }catch(Exception ex){throw new ArgumentException(SopNode.ChannelName(f.channel)+": "+ex.Message,ex);}}
                fxReadings[n.id]=new FxReading{translate=copy.translate,rotation=copy.rotation,scale=copy.scale,iteration=pass?.index??-1,beginId=pass?.beginId};
            }return copy;
        }
        // To inspect an inner End, enter its enclosing frames first using each End's
        // debug index (or zero). Do not evaluate sibling branches or publish geometry.
        public Value PreviewIteration(string endId,int index)
        {
            if(endId==null||!byId.TryGetValue(endId,out var target)||target.op!=SopOp.ForEachEnd)throw new ArgumentException("Select a ForEach End");
            if(target.ignored)return Run(target.id);
            var free=Dependencies(target); var path=new List<SopNode>(); var seen=new HashSet<string>();
            bool Find(SopNode n){if(n==target)return true;if(!seen.Add(n.id))return false;
                if(n.op==SopOp.ForEachBegin)return false;
                if(n.op==SopOp.ForEachEnd){if(Find(Source(Paired(n))))return true;path.Add(n);if(Find(Source(n)))return true;path.RemoveAt(path.Count-1);return false;}
                foreach(var id in n.inputs)if(!string.IsNullOrEmpty(id)&&byId.TryGetValue(id,out var src)&&Find(src))return true;return false;}
            if(free.Count>0 && graph.output!=null && byId.TryGetValue(graph.output,out var root))Find(root);
            Value Enter(int i)=>i==path.Count?RunLoop(target,index):RunLoop(path[i],path[i].debugMode?path[i].debugIteration:0,()=>Enter(i+1));
            return Enter(0);
        }
        Value RunLoop(SopNode end,int? single,Func<Value> inspect=null)
        {
            var begin=Paired(end);var body=Source(end);var input=Run(Source(begin).id);
            var scope=new LoopPass{beginId=begin.id,parent=pass};
            bool byClass = begin.loopMode == LoopMode.IntegerClass;
            var groups = byClass ? new SortedDictionary<int, List<Piece>>() : null;
            if (byClass) foreach (var p in input.pieces)
            {
                if (!p.classId.HasValue) throw SopFault.At(new ArgumentException("Missing integer class. Add Connectivity or select Piece mode"),begin);
                int key = p.classId.Value;
                if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = new List<Piece>());
                group.Add(p);
            }
            var keys = groups?.Keys.ToArray();
            scope.count = byClass ? keys.Length : input.pieces.Count;
            if (single.HasValue && (single < 0 || single >= scope.count)) throw SopFault.At(new ArgumentOutOfRangeException("iteration", "Iteration outside loop count " + scope.count),end);
            var output = new Value();
            var current = new Value();
            int first = single ?? 0, limit = single.HasValue ? first + 1 : scope.count;
            pass = scope;
            try
            {
                for (int i = first; i < limit; i++)
                {
                    scope.index = i; scope.value = byClass ? keys[i] : i;
                    current.pieces.Clear();
                    if (byClass) current.pieces.AddRange(groups[keys[i]]); else current.pieces.Add(input.pieces[i]);
                    scope.cache.Clear(); scope.cache.Add(begin.id, current);
                    if(inspect!=null)return inspect();
                    var result=Run(body.id);output.pieces.AddRange(result.pieces);output.points.AddRange(result.points);
                }
            }
            finally { pass = scope.parent; }
            output.notice = single.HasValue ? $"iteration {first}, count {scope.count}, value {scope.value}" : $"Iterations: {scope.count}";
            return output;
        }
    }
}

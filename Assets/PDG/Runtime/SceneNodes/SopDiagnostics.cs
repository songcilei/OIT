using System;
using System.Collections.Generic;

namespace PdgWorld.Sop
{
    // Keep existing exception types and their readable call chain. IDs, unlike labels, are unique.
    internal static class SopFault
    {
        const string Key="PDG.SceneSop.FailingNode";
        internal const string LayerKey="PDG.SceneSop.BakeLayer";
        internal static Exception Origin(Exception error)
        {
            for(var e=error;e!=null;e=e.InnerException) if(e.Data.Contains(Key)) return e;
            return null;
        }
        internal static string NodeId(Exception error)=>Origin(error)?.Data[Key] as string;
        internal static T At<T>(T error,SopNode node) where T:Exception
        {
            if(node!=null && Origin(error)==null)error.Data[Key]=node.id;
            return error;
        }
    }

    // Local to one host/window. A successful unrelated preview must not erase a known failure.
    internal sealed class SopIssues
    {
        struct Issue { internal string scope, node, message; }
        readonly List<Issue> items=new List<Issue>();
        SceneSopGraph graph;
        internal int Revision { get; private set; }
        internal string For(SceneSopGraph g,string node)
        {
            if(graph==g) for(int i=items.Count-1;i>=0;i--) if(items[i].node==node)return items[i].message;
            return null;
        }
        internal void Clear(){ if(items.Count>0){items.Clear();Revision++;}graph=null; }
        internal void Resolve(SceneSopGraph g,string scope,bool group=false)
        {
            if(graph!=g) {Clear();graph=g;return;}
            for(int i=items.Count-1;i>=0;i--)if(items[i].scope==scope || (group && items[i].scope.StartsWith(scope+"/",StringComparison.Ordinal))) {items.RemoveAt(i);Revision++;}
        }
        internal void Verified(SceneSopGraph g,string node)
        {
            if(graph!=g)return;
            for(int i=items.Count-1;i>=0;i--) if(items[i].node==node){items.RemoveAt(i);Revision++;}
        }
        internal void Fail(SceneSopGraph g,string scope,Exception e,string fallback=null)
        {
            Resolve(g,scope);
            string node=SopFault.NodeId(e)??fallback;if(string.IsNullOrEmpty(node))return;
            items.Add(new Issue{scope=scope,node=node,message=(SopFault.Origin(e)??e).Message});Revision++;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    public sealed partial class SceneSopWindow
    {
        internal Rect CreateGroupButton { get; private set; }
        void GroupToolbar()
        {
            using(new EditorGUI.DisabledScope(SelectionCount<2))
                if(GUILayout.Button(new GUIContent("Create Group","Group the selected nodes (layout only)"), EditorStyles.toolbarButton))
                    GroupSelection();
            if(Event.current.type==EventType.Repaint) CreateGroupButton=GUILayoutUtility.GetLastRect();
        }
        void GroupSelection()
        {
            var members=graph.nodes.Where(IsNodeSelected).Select(n=>n.id).ToList();
            if(members.Count<2)return;
            var ids=new HashSet<string>(members);
            if(graph.groups!=null && graph.groups.Any(g=>ids.SetEquals(g.members)))return;
            Edit("Create SOP group",()=>{
                if(graph.groups==null)graph.groups=new List<SopNodeGroup>();
                RemoveGroupMembers(ids);
                int number=1;while(graph.groups.Any(g=>g.title=="Group "+number))number++;
                graph.groups.Add(new SopNodeGroup {title="Group "+number, members=members});
            });
        }
        void RemoveGroupMembers(HashSet<string> ids)
        {
            if(graph.groups==null)return;
            foreach(var group in graph.groups) group.members.RemoveAll(ids.Contains);
            graph.groups.RemoveAll(g=>g.members.Count==0);
        }
        void GroupPanel(SopNode member)
        {
            var group=graph.groups?.Find(g=>g.members.Contains(member.id));
            if(group==null)return;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) {
                string title=EditorGUILayout.DelayedTextField("Group name",group.title).Trim();
                if(title.Length!=0 && title!=group.title)Edit("Rename SOP group",()=>group.title=title);
                if(GUILayout.Button(new GUIContent("Ungroup","Remove this frame and keep all nodes and wires")))
                    Edit("Ungroup SOP nodes",()=>graph.groups.Remove(group));
            }
        }
    }
}

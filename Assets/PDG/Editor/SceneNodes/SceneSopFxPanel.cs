using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    public sealed partial class SceneSopWindow
    {
        readonly Rect[] fxRects = new Rect[9]; string fxOwner;
        internal override bool KeepPanelForWire(int slot)=>slot<=-3 && graph && graph.nodes.Exists(n=>n.id==selected && n.op==SopOp.Transform);
        internal override bool DropWireOnPanel(int src,int slot,Vector2 screen)
        {
            if(!KeepPanelForWire(slot)||fxOwner!=selected)return false;
            for(int i=0;i<9;i++) if(fxRects[i].Contains(screen)){
                var n=graph.nodes.Find(x=>x.id==selected);InsertFx(n,i,graph.nodes[src],Metadata(slot));return true;
            }return false;
        }
        static float Base(SopNode n,int c)=>c<3?n.translate[c]:c<6?n.rotation[c-3]:n.scale[c-6];
        static FxChannel Channel(SopNode n,int c,bool create=false)
        {
            var f=n.fx?.FirstOrDefault(x=>x!=null&&x.channel==c);
            if(f==null&&create){f=new FxChannel{channel=c,formula=Base(n,c).ToString("R",CultureInfo.InvariantCulture)};
                var a=n.fx??Array.Empty<FxChannel>();Array.Resize(ref a,a.Length+1);a[a.Length-1]=f;n.fx=a;}
            return f;
        }
        internal void InsertFx(SopNode n,int c,SopNode begin,LoopParameter field)
        {
            if(!graph||!graph.nodes.Contains(n)||begin!=null&&!graph.nodes.Contains(begin))return;
            Edit("Insert SOP expression reference",()=>{
                string token="@";
                if(begin!=null){var bindings=n.aliases??Array.Empty<LoopAlias>();var a=bindings.FirstOrDefault(x=>x!=null&&x.beginId==begin.id);
                    if(a==null){string stem=new string((begin.label??"loop").ToLowerInvariant().Select(ch=>char.IsLetterOrDigit(ch)?ch:'_').ToArray()).Trim('_');
                        if(stem.Length==0||char.IsDigit(stem[0]))stem="loop_"+stem;string key=stem;int suffix=2;
                        while(bindings.Any(x=>x!=null&&x.name==key))key=stem+suffix++;
                        a=new LoopAlias{name=key,beginId=begin.id};Array.Resize(ref bindings,bindings.Length+1);bindings[bindings.Length-1]=a;n.aliases=bindings;}
                    token+=a.name+".";}
                token+=field.ToString().ToLowerInvariant();var f=Channel(n,c,true);string old=(f.formula??"").TrimEnd();
                f.formula=!f.enabled||old.Length==0||float.TryParse(old,NumberStyles.Float,CultureInfo.InvariantCulture,out _)?token:
                    old+("+-*/%(,".IndexOf(old[old.Length-1])>=0?"":" + ")+token;f.enabled=true;
            });
        }
        void FxMenu(SopNode n,int channel)
        {
            var menu=new GenericMenu();void Entry(string path,SopNode b,LoopParameter p)=>menu.AddItem(new GUIContent(path+"/"+p),false,()=>InsertFx(n,channel,b,p));
            foreach(var p in new[]{LoopParameter.Iteration,LoopParameter.Count,LoopParameter.Value}){
                Entry("Current loop",null,p);foreach(var b in graph.nodes.Where(x=>x.op==SopOp.ForEachBegin))Entry(b.label+" ("+b.id.Substring(0,6)+")",b,p);}
            menu.ShowAsContext();
        }
        void DrawTransformFx(SopNode n,SerializedProperty node)
        {
            string[] fields={"translate","rotation","scale"};
            for(int i=0;i<9;i++){
                int c=i;if(c%3==0)GUILayout.Label(new[]{"Translate","Rotate (degrees)","Scale"}[c/3],EditorStyles.boldLabel);
                var row=EditorGUILayout.GetControlRect(); float y=row.y,h=row.height;
                var input=new Rect(row.x+16,y,row.width-87,h);
                if(Event.current.type==EventType.Repaint){fxOwner=n.id; fxRects[c]=new Rect(GUIUtility.GUIToScreenPoint(input.position),input.size);}
                var f=Channel(n,c);bool active=f!=null && f.enabled;
                GUI.Label(new Rect(row.x,y,16,h),"XYZ"[c%3].ToString());
                if(GUI.Toggle(new Rect(input.xMax+3,y,32,h),active,"fx",EditorStyles.miniButton)!=active)
                    Edit("Toggle SOP expression",()=>Channel(n,c,true).enabled=!active);
                if(GUI.Button(new Rect(input.xMax+37,y,33,h),new GUIContent("@ ▾","Insert current loop or bind a Begin by ID"),EditorStyles.miniButton)) FxMenu(n,c);
                if(active){string text=EditorGUI.TextField(input,f.formula??"");if(f.formula!=text)Edit("Edit SOP expression",()=>f.formula=text);
                    if(f.SyntaxError!=null)EditorGUILayout.HelpBox(f.SyntaxError,MessageType.Error);
                    else if(host && host.last!=null && host.last.fxReadings.TryGetValue(n.id,out var r)){
                        float k=c<3?r.translate[c]:c<6?r.rotation[c-3]:r.scale[c-6];
                        EditorGUILayout.LabelField("  Last cook: "+k.ToString("G6")+(r.iteration<0?"":"   ·   iteration "+r.iteration),EditorStyles.miniLabel);}
                }else EditorGUI.PropertyField(input,node.FindPropertyRelative(fields[c/3]).FindPropertyRelative("xyz"[c%3].ToString()),GUIContent.none);
            }
            if(n.aliases!=null)foreach(var a in n.aliases)if(a!=null){
                var source=graph.nodes.Find(x=>x.op==SopOp.ForEachBegin && x.id==a.beginId);
                EditorGUILayout.LabelField("@"+a.name+" → "+(source!=null?source.label:"(missing Begin)"),EditorStyles.miniLabel);
            }
        }
    }
}

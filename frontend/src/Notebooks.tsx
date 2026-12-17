import { PagedTable } from "./PagedTable";
import { t as uiText } from "./i18n";
import {useEffect,useState} from "react";
import {useQuery,useMutation} from "@tanstack/react-query";
import {api,useConnections} from "./api";
type Entry={id:string;name:string;objectPath:string;sampleRows:number;updatedAt:string;createdBy:string;cells:number};
type Cell={id:string;kind:number;source:string;rows:(string|null)[][];columns:string[];error?:string;output?:string;ranAt?:string;total?:number};
type Notebook={id:string;name:string;sampleRows:number;objectPath:string;updatedAt:string;cells:Cell[]};
const root="/notebooks";
const types=["Note","SQL","Python"];
const samples=["","SELECT *\nFROM input\nLIMIT 20","df.head(20)"];
export function Notebooks(){
 const q=useQuery({queryKey:["notebooks"],queryFn:()=>api<{items:Entry[];edit:boolean}>(root)});
 const connections=useConnections();
 const [adding,show]=useState(false),[source,choose]=useState(""),[object,path]=useState(""),[del,remove]=useState("");
 const objects=useQuery({queryKey:["objects",source],enabled:!!source,queryFn:()=>api<{objects:{path:string}[]}>("/connections/"+source+"/objects")});
 const action=useMutation({mutationFn:(work:()=>Promise<void>)=>work()});
 const error=q.error??action.error??objects.error??connections.error;
 return <><div className="page-head"><div><h1>{uiText("Notebooks")}</h1><p className="muted">{uiText("Explore a read-only sample with SQL, Python and notes.")}</p></div>{q.data?.edit&&<button className="btn primary" onClick={()=>show(true)}>{uiText("+ New notebook")}</button>}</div>{error&&<p role="alert" className="notice bad">{error.message}</p>}
 {adding&&<form className="panel" onSubmit={e=>{e.preventDefault();const f=new FormData(e.currentTarget);action.mutate(async()=>{const n=await api<{id:string}>(root,"POST",{name:f.get("name"),connectionId:source,objectPath:object,sampleRows:Number(f.get("sampleRows"))});location.assign(root+"/"+n.id);});}}><h2>{uiText("New notebook")}</h2><div className="form-grid"><label>{uiText("Name")}<input name="name" required maxLength={120}/></label><label>{uiText("Connection")}<select aria-label={uiText("Connection")} required value={source} onChange={e=>{choose(e.target.value);path("");}}><option value="">{uiText("Choose")}</option>{connections.data?.filter(x=>x.canRead).map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label><label>{uiText("Dataset")}<input list="notebook-objects" required value={object} onChange={e=>path(e.target.value)}/></label><datalist id="notebook-objects">{objects.data?.objects.map(o=><option key={o.path} value={o.path}/>)}</datalist><label>{uiText("Sample rows")}<input type="number" min={10} required name="sampleRows" defaultValue={1000}/></label></div><button className="btn primary" disabled={action.isPending}>{uiText("Create notebook")}</button><button type="button" onClick={()=>show(false)}>{uiText("Cancel")}</button></form>}
 {q.isLoading&&<p role="status">{uiText("Loading notebooks…")}</p>}{q.data?.items.length===0&&<div className="empty-state"><h3>{uiText("No notebooks yet")}</h3></div>}
 <div className="chart-cards">{q.data?.items.map(n=><article key={n.id} className="chart-card"><a href={root+"/"+n.id}><b>{n.name}</b></a><p>{n.objectPath} · {n.sampleRows} {uiText("sample rows ·")} {n.cells} {uiText("cells")}</p><p className="small muted">{n.createdBy} · {new Date(n.updatedAt).toLocaleString()}</p>{q.data.edit&&<button onClick={()=>remove(n.id)}>{uiText("Delete")}</button>}</article>)}</div>
 {del&&<div className="notice"><p>{uiText("Delete this notebook and its saved cell outputs?")}</p><button onClick={()=>remove("")}>{uiText("Cancel")}</button><button disabled={action.isPending} onClick={()=>action.mutate(async()=>{await api(root+"/"+del,"DELETE");remove("");await q.refetch();})}>{uiText("Confirm delete")}</button></div>}</>;
}
export function NotebookEditor({id}:{id:string}){
 const base=root+"/"+id;
 const q=useQuery({queryKey:["notebook",id],queryFn:()=>api<{notebook:Notebook;edit:boolean;pipelines:{id:string;name:string}[]}>(base)});
 const cols=useQuery({queryKey:["notebook-columns",id],queryFn:()=>api<string[]>(base+"/columns")});
 const [draft,set]=useState<Notebook|null>(null),[target,choose]=useState(""),[message,notify]=useState(""),[deleting,remove]=useState(false);
 useEffect(()=>{set(null);notify("");},[id]);
 const nb=draft??q.data?.notebook;
 const action=useMutation({mutationFn:(work:()=>Promise<void>)=>work()});
 async function save(){
   if(!draft)return;
   await api(base,"POST",{revision:draft.updatedAt,name:draft.name,sampleRows:draft.sampleRows,cells:draft.cells.map(({id,kind,source})=>({id,kind,source}))});
   set(null);await q.refetch();
 }
 function update(list:Cell[]){if(nb)set({...nb,cells:list});}
 function move(i:number,to:number){if(!nb||to<0||to>=nb.cells.length)return;const cells=[...nb.cells];cells.splice(to,0,...cells.splice(i,1));update(cells);}
 function run(cell:string|null){action.mutate(async()=>{await save();await api(base+"/run","POST",{cell});await q.refetch();notify("Execution finished.");});}
 const error=q.error??action.error??cols.error;
 if(!nb)return <p role={error?"alert":"status"}>{error?.message??"Loading notebook…"}</p>;
 const edit=q.data?.edit;const busy=action.isPending;
 return <><div className="page-head"><div><h1>{nb.name}</h1><p className="muted">{nb.objectPath} {uiText("· sample of")} {nb.sampleRows} {uiText("rows · read only")} {draft?" · unsaved changes":""}</p></div><div className="page-actions"><a className="btn" href={root}>{uiText("All notebooks")}</a>{edit&&<><button disabled={busy} onClick={()=>action.mutate(async()=>{await save();notify("Saved.");})}>{uiText("Save")}</button><button className="btn primary" disabled={busy} onClick={()=>run(null)}>{uiText("Run all")}</button><button onClick={()=>remove(true)}>{uiText("Delete")}</button></>}</div></div>
 {error&&<p role="alert" className="notice bad">{error.message}</p>}{message&&<p role="status">{message}</p>}
 <section className="panel"><h2>{uiText("Dataset")}</h2><p>{nb.objectPath}</p><p>{cols.data?.join(" · ")}</p>{edit&&<label>{uiText("Name")}<input value={nb.name} onChange={e=>set({...nb,name:e.target.value})}/></label>}</section>
 {nb.cells.map((c,i)=><section className="panel" key={c.id}><div className="panel-head"><h2>{i+1}. {types[c.kind]}</h2>{edit&&<div className="toolbar"><button disabled={busy||!i} onClick={()=>move(i,i-1)}>{uiText("Move up")}</button><button disabled={busy||i===nb.cells.length-1} onClick={()=>move(i,i+1)}>{uiText("Move down")}</button><button disabled={busy} onClick={()=>update(nb.cells.filter(x=>x.id!==c.id))}>{uiText("Remove cell")}</button>{c.kind!==0&&<button disabled={busy} onClick={()=>run(c.id)}>{uiText("Run cell")}</button>}</div>}</div><textarea className="mono nb-src" aria-label={"Cell "+(i+1)+" source"} rows={Math.min(30,Math.max(2,c.source.split("\n").length+1))} spellCheck={false} readOnly={!edit||busy} value={c.source} onChange={e=>update(nb.cells.map(x=>x.id===c.id?{...x,source:e.target.value}:x))}/>
 {c.output&&<pre className="nb-out">{c.output}</pre>}{c.error&&<pre role="alert" className="notice bad">{c.error}</pre>}{!!c.columns?.length&&<div className="scroll"><PagedTable className="data"><thead><tr>{c.columns.map((v,j)=><th key={j}>{v}</th>)}</tr></thead><tbody>{c.rows?.map((r,j)=><tr key={j}>{r.map((v,k)=><td key={k}>{v??"—"}</td>)}</tr>)}</tbody></PagedTable></div>}
 {edit&&c.kind!==0&&c.ranAt&&!c.error&&<div className="toolbar"><select aria-label={uiText("Target pipeline")} value={target} onChange={e=>choose(e.target.value)}><option value="">{uiText("Choose a pipeline")}</option>{q.data?.pipelines.map(p=><option key={p.id} value={p.id}>{p.name}</option>)}</select><button disabled={!target||busy} onClick={()=>action.mutate(async()=>{await save();const p=await api<{name:string}>(base+"/promote","POST",{cell:c.id,pipeline:target});notify("Added to "+p.name);})}>{uiText("Add to pipeline")}</button></div>}</section>)}
 {edit&&<div className="toolbar">{types.map((k,i)=><button disabled={busy} key={k} onClick={()=>update([...nb.cells,{id:crypto.randomUUID(),kind:i,source:samples[i],rows:[],columns:[]}])}>+ {k} {uiText("cell")}</button>)}</div>}
 {deleting&&<div className="notice"><p>{uiText("Delete this notebook?")}</p><button onClick={()=>remove(false)}>{uiText("Cancel")}</button><button disabled={busy} onClick={()=>action.mutate(async()=>{await api(base,"DELETE");location.assign(root);})}>{uiText("Confirm delete")}</button></div>}</>;
}

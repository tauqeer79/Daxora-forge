import {useEffect,useState} from "react";
import {useMutation,useQuery} from "@tanstack/react-query";
import {useLocation,useNavigate} from "react-router-dom";
import {api} from "./api";
import {Diagram} from "./Diagram";
type Item={kind:number;label:string;id:string;name:string;projectId:string|null};
type Details={project:{id:string;name:string;description:string;color:string};focus:string|null;canFocus:boolean;owner:boolean;edit:boolean;canRun:boolean;dashboardOnly:boolean;myId:string;items:Item[];members:{userId:string;displayName:string;userName:string;role:number}[];roles:{value:number;label:string}[];candidates:{id:string;displayName:string;userName:string}[]};
type Node={id:string;label:string;detail:string;kind:string;status:string;pipelineId:string|null};
const itemHref=(i:Item)=>["/pipelines/"+i.id,"/data-sources","/scenarios","/charts/edit?id="+i.id,"/dashboards/"+i.id][i.kind];
export function ProjectDetail({id}:{id:string}){
 const base="/projects/"+id;
 const location=useLocation(),navigate=useNavigate();const tab=new URLSearchParams(location.search).get("tab")??"overview";
 const q=useQuery({queryKey:["project",id],queryFn:()=>api<Details>(base)});
 const [node,select]=useState(""),[danger,confirm]=useState<"delete"|string|null>(null),[notice,message]=useState("");
 const [candidate,pick]=useState(""),[role,setRole]=useState(3),[existing,choose]=useState("");
 const run=useMutation({mutationFn:(f:()=>Promise<void>)=>f(),onSuccess:()=>q.refetch()});
 const d=q.data;
 useEffect(()=>{if(d?.canFocus&&d.focus!==id)run.mutate(async()=>{await api("/application/focus","POST",{projectId:id});window.location.reload();});},[id,d?.focus,d?.canFocus]);
 const flow=useQuery({queryKey:["project",id,"flow"],enabled:!!d&&!d.dashboardOnly&&d.focus===id&&["overview","flow"].includes(tab),queryFn:()=>api<{nodes:Node[];edges:{from:string;to:string}[]}>(base+"/flow")});
 if(!d)return <p role={q.error?"alert":"status"}>{q.error?.message??"Loading project…"}</p>;
 const mine=d.items.filter(i=>i.projectId===id),members=d.members;
 const titles=(d.dashboardOnly?["overview"]:["overview","flow","items","members",...(d.owner?["settings"]:[])]);
 const write=(path:string,body:unknown,msg:string)=>run.mutate(async()=>{await api(base+path,"POST",body);message(msg);});
 const itemLink=(i:Item)=><a href={itemHref(i)}>{i.name}</a>;
 const memberRole=(user:string,r:number|null)=>write("/members",{user,role:r},"Membership updated.");
 const err=run.error??flow.error;
 return <><div className="page-head"><div><h1>{d.project.name}</h1><p className="muted">{d.project.description}</p></div><div className="page-actions"><a className="btn" href="/projects?leave=1">All projects</a>{d.canRun&&<button disabled={run.isPending} onClick={()=>run.mutate(async()=>{const out=await api<{url:string}>(base+"/run","POST");window.location.assign(out.url);})}>Run all</button>}</div></div>
 {err&&<p role="alert" className="notice bad">{err.message}</p>}{notice&&<p role="status">{notice}</p>}
 <nav className="tabs">{titles.map(t=><button className={t===tab?"on":""} onClick={()=>navigate(base+"?tab="+t)} key={t}>{t.charAt(0).toUpperCase()+t.slice(1)}</button>)}</nav>
 {d.dashboardOnly?<section className="panel"><h2>Dashboards</h2>{mine.map(i=><p key={i.id}>{itemLink(i)}</p>)}</section>:
 (tab==="overview"||tab==="flow")?<><div className="kpis">{["Pipeline","Connection","Scenario","Dashboard","Chart"].map(k=><div className="kpi" key={k}><span>{k}</span><b>{mine.filter(i=>i.label===k).length}</b></div>)}</div>
 <section className="panel"><div className="panel-head"><h2>Project flow</h2>{d.edit&&<a className="btn primary" href="/quick-load">Quick load</a>}</div>{flow.isLoading&&<p role="status">Loading flow…</p>}{flow.data?.nodes.length?<><Diagram items={flow.data.nodes.map(n=>({id:n.id,title:n.label,kind:n.kind}))} links={flow.data.edges} onSelect={select}/>{flow.data.nodes.filter(n=>n.id===node).map(n=><div key={n.id}><h3>{n.label}</h3><p>{n.detail} · {n.status}</p>{n.pipelineId&&<a href={"/pipelines/"+n.pipelineId}>Open pipeline</a>}</div>)}</>:<p>No flow nodes in this project.</p>}</section><section className="panel"><h2>Project items</h2>{mine.map(i=><p key={i.id}>{itemLink(i)}</p>)}</section></>:
 tab==="items"?<section className="panel"><h2>Items</h2>{d.edit&&<div className="toolbar"><label>Add existing item<select value={existing} onChange={e=>choose(e.target.value)}><option value="">Choose</option>{d.items.filter(i=>i.projectId!==id).map(i=><option key={i.id} value={i.id}>{i.label} · {i.name}</option>)}</select></label><button disabled={!existing||run.isPending} onClick={()=>{const item=d.items.find(i=>i.id===existing);if(item)write("/items",{kind:item.kind,item:item.id,intoProject:true},"Item added.");choose("");}}>Add</button></div>}
 <table className="data"><thead><tr><th>Name</th><th>Kind</th><th/></tr></thead><tbody>{mine.map(i=><tr key={i.id}><td>{itemLink(i)}</td><td>{i.label}</td><td>{d.edit&&<button onClick={()=>write("/items",{kind:i.kind,item:i.id,intoProject:false},"Item moved to shared space.")}>Move to shared space</button>}</td></tr>)}</tbody></table></section>:
 tab==="members"?<section className="panel"><h2>Members</h2><table className="data"><thead><tr><th>User</th><th>Role</th><th/></tr></thead><tbody>{members.map(m=><tr key={m.userId}><td>{m.displayName} · {m.userName}</td><td>{d.owner&&m.role!==4?<select value={m.role} onChange={e=>memberRole(m.userId,Number(e.target.value))}>{d.roles.filter(r=>r.value!==4).map(r=><option value={r.value} key={r.value}>{r.label}</option>)}</select>:d.roles.find(r=>r.value===m.role)?.label}</td><td>{d.owner&&m.role!==4&&<><button onClick={()=>memberRole(m.userId,null)}>Remove</button><button onClick={()=>confirm(m.userId)}>Transfer ownership</button></>}</td></tr>)}</tbody></table>
 {d.owner&&<div className="toolbar"><select aria-label="Member to add" value={candidate} onChange={e=>pick(e.target.value)}><option value="">Choose a user</option>{d.candidates.filter(c=>!members.some(m=>m.userId===c.id)).map(c=><option key={c.id} value={c.id}>{c.displayName} · {c.userName}</option>)}</select><select aria-label="Member role" value={role} onChange={e=>setRole(Number(e.target.value))}>{d.roles.filter(r=>r.value!==4).map(r=><option key={r.value} value={r.value}>{r.label}</option>)}</select><button disabled={!candidate||run.isPending} onClick={()=>{memberRole(candidate,role);pick("");}}>Add member</button></div>}</section>:
 tab==="settings"&&d.owner?<form className="panel" onSubmit={e=>{e.preventDefault();write("/settings",Object.fromEntries(new FormData(e.currentTarget)),"Project settings saved.");}}><h2>Settings</h2><label>Name<input name="name" required maxLength={80} defaultValue={d.project.name}/></label><label>Description<input name="description" maxLength={500} defaultValue={d.project.description}/></label><label>Colour<input type="color" name="color" defaultValue={d.project.color}/></label><button className="btn primary" disabled={run.isPending}>Save details</button><button type="button" onClick={()=>confirm("delete")}>Delete project</button></form>:null}
 {danger&&<section className="panel"><h3>{danger==="delete"?"Delete this project?":"Transfer ownership to the selected member?"}</h3><button onClick={()=>confirm(null)}>Cancel</button><button disabled={run.isPending} onClick={()=>run.mutate(async()=>{if(danger==="delete"){await api(base,"DELETE");window.location.assign("/projects");}else{await api(base+"/ownership","POST",{user:danger,role:null});confirm(null);message("Ownership transferred.");}})}>Confirm</button></section>}</>;
}

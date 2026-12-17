import { PagedTable } from "./PagedTable";
import { t as uiText } from "./i18n";
import {useState} from "react";
import {useMutation} from "@tanstack/react-query";
import {api,useConnections} from "./api";
import {SourceObjects} from "./ProjectNew";
type ObjectRef={connectionId:string;objectPath:string};
type Option={style:number;title:string;recommended:boolean;why:string;tables:string[]};
type Shape={modelId:string;roles:string[];relationships:string[];options:Option[];recommended:Option};
type Copy={object:string;targetTable:string;load:string;write:string;columns:number;key:string|null;watermark:string|null;rules:string[];evidence:string[];problem:string|null};
type Built={rows:{object:string;pipelineId:string|null;outcome:string;ok:boolean}[];scenario?:string;notes?:string[]};
export function QuickLoad(){
 const links=useConnections();
 const first=new URLSearchParams(location.search).get("source");
 const [ids,chooseIds]=useState<string[]>(first?[first]:[]),[objects,pick]=useState<ObjectRef[]>([]);
 const [target,dest]=useState(""),[schema,setSchema]=useState("dbo"),[schedule,rate]=useState(1),[time,at]=useState("02:00");
 const [shape,review]=useState<Shape|null>(null),[option,choose]=useState<number>(0),[copy,copyPlan]=useState<Copy[]|null>(null),[built,result]=useState<Built|null>(null);
 const action=useMutation({mutationFn:(run:()=>Promise<void>)=>run()}); const busy=action.isPending;
 function clear(){review(null);copyPlan(null);result(null);}
 const requests=()=>ids.map(id=>({sourceConnectionId:id,objects:objects.filter(o=>o.connectionId===id).map(o=>o.objectPath),targetConnectionId:target,schema,tablePrefix:"Stg_",schedule,nightlyTime:time})).filter(r=>r.objects.length);
 const ready=!!objects.length&&!!target&&!!schema.trim()&&!busy;
 return <><div className="page-head"><div><h1>{uiText("Quick load")}</h1><p className="muted">{uiText("Choose source tables and a destination, review the warehouse design, and build the pipelines.")}</p></div></div>
 {(action.error??links.error)&&<p role="alert" className="notice bad">{(action.error??links.error)?.message}</p>}
 <fieldset disabled={busy} className="panel"><legend>{uiText("Sources")}</legend><div className="toolbar">{links.data?.filter(c=>c.canRead).map(c=><label key={c.id}><input type="checkbox" checked={ids.includes(c.id)} onChange={e=>{clear();chooseIds(e.target.checked?[...ids,c.id]:ids.filter(x=>x!==c.id));pick(objects.filter(o=>o.connectionId!==c.id));}}/>{c.name}</label>)}<a className="btn" href="/data-sources?new=1&returnUrl=%2Fquick-load">{uiText("+ New source")}</a></div>
 {ids.map(id=><SourceObjects key={id} name={links.data?.find(c=>c.id===id)?.name??"Source"} id={id} selected={objects} change={rows=>{clear();pick(rows);}}/>)}</fieldset>
 <fieldset disabled={busy} className="panel"><legend>{uiText("Destination and refresh")}</legend><div className="form-grid"><label>{uiText("Destination")}<select aria-label={uiText("Destination")} value={target} onChange={e=>{clear();dest(e.target.value);}}><option value="">{uiText("Choose")}</option>{links.data?.filter(c=>c.canWrite).map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label><label>{uiText("Schema")}<input value={schema} onChange={e=>{clear();setSchema(e.target.value);}}/></label><label>{uiText("Refresh")}<select value={schedule} onChange={e=>{clear();rate(Number(e.target.value));}}><option value={1}>{uiText("Nightly")}</option><option value={2}>{uiText("Hourly")}</option><option value={0}>{uiText("Only when I run it")}</option></select></label>{schedule===1&&<label>{uiText("At")}<input type="time" value={time} onChange={e=>{clear();at(e.target.value);}}/></label>}</div></fieldset>
 <div className="toolbar"><button className="btn primary" disabled={!ready} onClick={()=>action.mutate(async()=>{clear();const s=await api<Shape>("/quick-load/shape","POST",objects);review(s);choose(s.recommended.style);})}>{uiText("Analyze and recommend")}</button><button disabled={!ready} onClick={()=>action.mutate(async()=>{clear();copyPlan(await api<Copy[]>("/quick-load/copy-plan","POST",requests()));})}>{uiText("Plan table copies")}</button></div>
 {shape&&<section className="panel"><h2>{uiText("Recommended warehouse design")}</h2><div className="ql-shapes">{shape.options.map(o=><label key={o.style} className={"ql-shape "+(option===o.style?"sel":"")}><input type="radio" name="shape" checked={option===o.style} disabled={busy||!!built} onChange={()=>choose(o.style)}/><b>{o.title}</b> {o.recommended&&<span className="chip">{uiText("Recommended")}</span>}<p>{o.why}</p><small>{o.tables.join(", ")}</small></label>)}</div><details><summary>{uiText("Tables and relationships")}</summary>{[...shape.roles,...shape.relationships].map((x,i)=><p key={i}>{x}</p>)}</details></section>}
 {copy&&<section className="panel"><h2>{uiText("Copy plan")}</h2><PagedTable className="data"><thead><tr>{["Source","Destination","Key","Watermark","Load","Quality"].map(h=><th key={h}>{h}</th>)}</tr></thead><tbody>{copy.map((r,i)=><tr key={i}><td>{r.object}</td><td>{r.targetTable}</td><td>{r.key}</td><td>{r.watermark}</td><td>{r.load} · {r.write}</td><td>{r.problem??r.rules.join(", ")}<details><summary>{uiText("Evidence")}</summary>{r.evidence.join(" · ")}</details></td></tr>)}</tbody></PagedTable></section>}
 {(shape||copy)&&!built&&<button className="btn primary" disabled={!ready} onClick={()=>action.mutate(async()=>{result(shape?await api<Built>("/quick-load/build","POST",{modelId:shape.modelId,style:option,target,schema,schedule,time}):await api<Built>("/quick-load/copy","POST",requests()));})}>{uiText("Build pipelines")}</button>}
 {busy&&<p role="status">{uiText("Working…")}</p>}{built&&<section className="panel"><h2>{uiText("Generated pipelines")}</h2>{built.rows.map((r,i)=><p key={i}>{r.pipelineId?<a href={"/pipelines/"+r.pipelineId}>{r.object}</a>:r.object} · {r.outcome}</p>)}{built.scenario&&<p>{uiText("Scenario:")} {built.scenario}</p>}{built.notes?.map(n=><p key={n}>{n}</p>)}</section>}</>;
}

import { PagedTable } from "./PagedTable";
import { t as uiText } from "./i18n";
import { useState } from "react";
import { useQuery,useMutation } from "@tanstack/react-query";
import { api } from "./api";
type Version={id:string;validatedAt:string;active:boolean;rows:number;tables:number;storageBytes:number;sharedSnapshotSchema?:string;retained:boolean};
type Policy={enabled:boolean;keepVersions:number;minimumAgeDays:number};
export function Versions({id}:{id:string}){
 const base="/publications/"+id;
 const versions=useQuery({queryKey:["versions",id],queryFn:()=>api<Version[]>(base+"/versions")});
 const policy=useQuery({queryKey:["retention",id],queryFn:()=>api<Policy>(base+"/retention")});
 const [decision,decide]=useState<{version:Version;action:"restore"|"retire"}|null>(null);
 const [editing,set]=useState<Policy|null>(null);
 const active=versions.data?.find(v=>v.active);
 const submit=useMutation({mutationFn:async()=>{if(!decision||!active)throw Error("Select an inactive version.");
   await api("/publications/"+decision.version.id+"/"+decision.action,"POST",{expectedActive:active.id});
 },onSuccess:async()=>{decide(null);await versions.refetch();}});
 const save=useMutation({mutationFn:()=>api(base+"/retention","PUT",editing),onSuccess:async()=>{set(null);await policy.refetch();}});
 const refresh=useMutation({mutationFn:()=>api<{id:string}>(base+"/refresh","POST"),onSuccess:j=>location.assign("/workspace#/job/"+j.id)});
 const error=versions.error??submit.error??save.error??refresh.error;
 return <section className="panel"><div className="panel-head"><h2>{uiText("Published versions")}</h2><button disabled={refresh.isPending} onClick={()=>refresh.mutate()}>{uiText("Refresh warehouse")}</button></div>
 {error&&<p role="alert" className="notice bad">{error.message}</p>}{versions.isLoading&&<p role="status">{uiText("Loading versions…")}</p>}
 <div className="scroll"><PagedTable className="data"><thead><tr>{["Validated","Status","Tables","Rows","Storage","Actions"].map(x=><th key={x}>{x}</th>)}</tr></thead><tbody>{versions.data?.map(v=><tr key={v.id}><td>{new Date(v.validatedAt).toLocaleString()}</td><td>{v.active?"Active":v.retained?"Retained":"Retired"}</td><td>{v.tables}</td><td>{v.rows}</td><td>{v.sharedSnapshotSchema ? <span title={v.sharedSnapshotSchema}>{uiText("Shared immutable snapshot")}</span> : <>{v.storageBytes.toLocaleString()} {uiText("bytes")}</>}</td><td>{!v.active&&v.retained&&<><button onClick={()=>decide({version:v,action:"restore"})}>{uiText("Restore")}</button>{policy.data?.enabled&&<button onClick={()=>decide({version:v,action:"retire"})}>{uiText("Retire snapshot")}</button>}</>}</td></tr>)}</tbody></PagedTable></div>
 {decision&&<div className="help-box"><p>{decision.action==="restore"?"Activate the selected warehouse version?":"Remove the selected inactive physical snapshot and retain its audit receipt?"} {decision.version.id}</p><button disabled={submit.isPending} onClick={()=>submit.mutate()}>{uiText("Confirm")}</button><button onClick={()=>decide(null)}>{uiText("Cancel")}</button></div>}
 {policy.data&&<details><summary>{uiText("Version retention")}</summary><p>{policy.data.enabled?"Enabled":"Disabled"} {uiText("· Keep")} {policy.data.keepVersions} {uiText("versions for at least")} {policy.data.minimumAgeDays} {uiText("days.")}</p>{!editing?<button onClick={()=>set(policy.data)}>{uiText("Edit policy")}</button>:<form onSubmit={e=>{e.preventDefault();save.mutate();}}><label><input type="checkbox" checked={editing.enabled} onChange={e=>set({...editing,enabled:e.target.checked})}/>{uiText("Enable retirement of eligible inactive snapshots")}</label><label>{uiText("Versions to keep")}<input required type="number" min="1" value={editing.keepVersions} onChange={e=>set({...editing,keepVersions:Number(e.target.value)})}/></label><label>{uiText("Minimum age (days)")}<input required type="number" min="0" value={editing.minimumAgeDays} onChange={e=>set({...editing,minimumAgeDays:Number(e.target.value)})}/></label><button className="btn primary" disabled={save.isPending}>{uiText("Save policy")}</button><button type="button" onClick={()=>set(null)}>{uiText("Cancel")}</button></form>}</details>}</section>;
}

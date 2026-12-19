import {useTranslation} from "react-i18next";
import {useState} from "react";
import type {Review,SummarySelection,SummaryAdvice,Formula} from "./api";

type Props={review:Review;enabled:boolean;busy:boolean;onDisable:()=>void;save:(edit:{usage:string;selections:SummarySelection[]})=>void};
export function SummaryCard({review,enabled,busy,onDisable,save}:Props){
  const {t}=useTranslation();
  const {usage,summaries}=review;
  const selections=summaries.map(({entityId,dimensions,levels,formulas})=>({entityId,dimensions,levels,formulas}));
  const count=selections.reduce((n,s)=>n+s.levels.length,0);
  const only=usage==="SummaryOnly";
  const [confirmLoss,ask]=useState(false);
  const useful=summaries.some(s=>!!s.preferredLevel);
  function choose(next:string){
    ask(false);
    if(next==="SummaryOnly"){ask(true);return;}
    save({usage:next,selections:next==="Custom"?selections:[]});
  }
  function toggle(id:string,field:"levels"|"dimensions",key:string){
    save({usage,selections:selections.map(s=>s.entityId===id?{...s,[field]:s[field].includes(key)?s[field].filter(x=>x!==key):[...s[field],key]}:s)});
  }
  return <fieldset className="panel" disabled={busy} aria-busy={busy}>
    <label>{t("Warehouse output")}
      <select disabled={selections.some(s=>s.formulas?.length)} value={usage} onChange={e=>choose(e.target.value)}>
        <option value="Detail">{t("Detailed warehouse only")}</option>
        <option value="Both">{t("Detail and summaries")}</option>
        <option value="SummaryOnly">{t("Summaries only")}</option>
        <option value="Custom">{t("Custom transformations and calculations")}</option>
        <optgroup label={t("Dashboard preferences")}>
          <option value="Live">{t("Fast live dashboards / DirectQuery")}</option>
          <option value="Import">{t("Imported dashboards")}</option>
        </optgroup>
      </select>
    </label>
    <small>{t(usage==="Detail"?"Keep every record for flexible analysis.":only?"Publish grouped totals without the original rows.":usage==="Custom"?"Choose periods, groupings and optional calculations.":"Keep every record and add selected totals for dashboards.")}</small>
    {selections.some(s=>s.formulas?.length)&&<small>{t("Remove saved calculations before changing dashboard usage")}</small>}
    <p>{t(useful?"Recommended: keep detail and add summaries for repeated dashboard totals.":"Recommended: keep detail until a useful reduction is verified.")}</p>
    {(confirmLoss||only)&&<div role="alert">
      <strong>{t("Summaries only")}</strong> · {t("No individual records, dimension tables or drill-through will be published. Use a new schema. Source data stays intact.")}
      <p>{t("Keep detail if you need to check a single transaction, change the grouping or calculate distinct customers later.")}</p>
      {summaries.map(s=>{
        const missing=s.excluded.filter(x=>!s.sumInputs?.includes(x));
        return <section key={s.entityId}>
          <strong>{s.name}</strong>
          <div>{t("Periods")}: {s.levels.join(", ")||"—"} · {t("Available filters")}: {[...new Set([...s.required,...s.dimensions])].join(", ")||"—"}</div>
          <div>{t("Planned totals")}: {["Row count",...s.sumInputs??[]].join(", ")}</div>
          {missing.length>0&&<div>{t("Unavailable as detail filters")}: {missing.join(", ")}</div>}
          {!!missing.some(x=>s.numericInputs?.includes(x))&&<strong>{t("Some numeric fields have no planned sum. Keep detail if you need their original values.")}</strong>}
        </section>
      })}
      {confirmLoss&&<>
        {selections.some(s=>!s.levels.length)&&<p>{t("Choose a summary period for every fact first.")}</p>}
        <button type="button" disabled={selections.some(s=>!s.levels.length)} onClick={()=>{ask(false);save({usage:"SummaryOnly",selections})}}>{t("I approve excluding detail")}</button>
        <button type="button" onClick={()=>ask(false)}>{t("Cancel")}</button>
      </>}
    </div>}
    {usage!=="Detail" && <>
      {!only && count>0 && <label className="check"><input type="checkbox" checked={enabled} onChange={e=>e.target.checked?save({usage,selections}):onDisable()}/>
        {t("Include recommended summaries")} ({count})</label>}
      {summaries.map(s=><details key={s.entityId}>
        <summary>{s.name} · {s.rows.toLocaleString()} {t(s.complete?"rows":"sample rows")} · {s.levels.length?s.levels.map(l=>t(l)).join(", "):t("Detail only")}</summary>
        <p>{t(s.reason)}</p>
        {s.available.length>0 && <strong>{t("Group by")}</strong>}
        {s.available.map(d=><label className="check" key={d}><input type="checkbox" checked={s.dimensions.includes(d)} onChange={()=>toggle(s.entityId,"dimensions",d)}/>{d}</label>)}
        {s.required.length>0 && <p>{t("Always grouped")}: {s.required.join(", ")}</p>}
        {s.options.map(o=><label key={o.level} className="check" title={t(o.evidence)}>
          <input type="checkbox" disabled={only && s.levels.length===1 && s.levels.includes(o.level)} checked={s.levels.includes(o.level)} onChange={()=>toggle(s.entityId,"levels",o.level)}/>
          {t(o.level)} {s.date} · {o.groups==null?t("Size unknown"):t("Estimated rows")+" ≤ "+o.groups.toLocaleString()+" · "+o.reduction+"% "+t("reduction")+" · ~"+Math.ceil((o.bytes??0)/1024)+" KiB"}
          {o.level===s.preferredLevel?" · "+t("Recommended"):""}
        </label>)}
        {!only&&<p>{t("Use detail for other filters and drill-through.")}</p>}
        {s.levels.length>0 && <Calculations key={JSON.stringify(s.formulas)} advice={s} change={formulas=>save({usage,selections:selections.map(item=>item.entityId===s.entityId?{...item,formulas}:item)})}/>}
        <details><summary>{t("Other fields")}</summary>{s.excluded.join(", ")}</details>
      </details>)}
    </>}
  </fieldset>;
}

function Calculations({advice:s,change}:{advice:SummaryAdvice;change:(items:Formula[])=>void}){
  const {t}=useTranslation();
  const [kind,setKind]=useState("Ratio");
  const [value,setValue]=useState(""),[by,setBy]=useState(""),[output,setOutput]=useState("");
  const items=s.formulas??[], snapshot=kind==="Opening"||kind==="Closing", distinct=kind==="ExactDistinct";
  const fields=distinct?s.distinctInputs:s.numericInputs;
  const second=distinct?null:snapshot?s.date:by;
  return <details open={items.length>0}>
    <summary>{t("Advanced calculations")} ({items.length})</summary>
    <p>{t("PostgreSQL only. Recalculate from detail when changing the grouping.")}</p>
    {items.map((item,i)=><p key={item.output}>{item.output} · {item.kind} ({item.value}{item.by?", "+item.by:""})
      <button type="button" onClick={()=>change(items.filter((_,j)=>i!==j))}>{t("Remove")}</button></p>)}
    {s.suggestedMeasures?.map(m=><p key={m.output}>
      <button type="button" onClick={()=>change([...items,m])}>{t("Include")} {m.output.replaceAll("_"," ")}</button>
      {" "}{m.kind} ({m.value}{m.by?", "+m.by:""})
    </p>)}
    <label>{t("Calculation")}<select value={kind} onChange={e=>{setKind(e.target.value);setValue("");setBy("")}}>
      {["Ratio","Percentage","WeightedMean","WeightedPercentage","ExactDistinct","Opening","Closing"].map(k=><option key={k} value={k}>{t(k.replace(/([a-z])([A-Z])/g,"$1 $2"))}</option>)}
    </select></label>
    <label>{t("Value")}<select value={value} onChange={e=>setValue(e.target.value)}><option value="">{t("Choose")}</option>{fields?.map(n=><option key={n}>{n}</option>)}</select></label>
    {snapshot?<p>{t("Group by each series. Each date must be unique within the group.")} {s.date}</p>:!distinct&&<label>{t(kind.startsWith("Weighted")?"Weight":"Denominator")}<select value={by} onChange={e=>setBy(e.target.value)}><option value="">{t("Choose")}</option>{s.numericInputs?.map(n=><option key={n}>{n}</option>)}</select></label>}
    <label>{t("Output name")}<input value={output} placeholder="Metric_name" onChange={e=>setOutput(e.target.value)}/></label>
    <button type="button" disabled={!fields?.includes(value)||(!distinct&&!second)||!/^[A-Za-z_][A-Za-z0-9_]{0,62}$/.test(output)}
      onClick={()=>change([...items,{kind,value,by:second,output}])}>{t("Add calculation")}</button>
  </details>;
}

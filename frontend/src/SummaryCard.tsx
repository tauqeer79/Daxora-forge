import {useTranslation} from "react-i18next";
import type {Review,SummarySelection} from "./api";

type Props={review:Review;enabled:boolean;busy:boolean;onDisable:()=>void;save:(edit:{usage:string;selections:SummarySelection[]})=>void};
export function SummaryCard({review,enabled,busy,onDisable,save}:Props){
  const {t}=useTranslation();
  const {usage,summaries}=review;
  const selections=summaries.map(({entityId,dimensions,levels})=>({entityId,dimensions,levels}));
  const count=selections.reduce((n,s)=>n+s.levels.length,0);
  function toggle(id:string,field:"levels"|"dimensions",key:string){
    save({usage,selections:selections.map(s=>s.entityId===id?{...s,[field]:s[field].includes(key)?s[field].filter(x=>x!==key):[...s[field],key]}:s)});
  }
  return <fieldset className="panel" disabled={busy} aria-busy={busy}>
    <label>{t("Dashboard usage")}
      <select value={usage} onChange={e=>save({usage:e.target.value,selections:[]})}>
        <option value="Both">{t("Detail and summaries")}</option>
        <option value="Live">{t("Fast live dashboards / DirectQuery")}</option>
        <option value="Import">{t("Imported dashboards")}</option>
        <option value="Detail">{t("Detailed data only")}</option>
      </select>
    </label>
    {usage!=="Detail" && <>
      {count>0 && <label className="check"><input type="checkbox" checked={enabled} onChange={e=>e.target.checked?save({usage,selections}):onDisable()}/>
        {t("Include recommended summaries")} ({count})</label>}
      {summaries.map(s=><details key={s.entityId}>
        <summary>{s.name} · {s.rows.toLocaleString()} {t(s.complete?"rows":"sample rows")} · {s.levels.length?s.levels.map(l=>t(l)).join(", "):t("Detail only")}</summary>
        <p>{t(s.reason)}</p>
        {s.available.length>0 && <strong>{t("Group by")}</strong>}
        {s.available.map(d=><label className="check" key={d}><input type="checkbox" checked={s.dimensions.includes(d)} onChange={()=>toggle(s.entityId,"dimensions",d)}/>{d}</label>)}
        {s.required.length>0 && <p>{t("Always grouped")}: {s.required.join(", ")}</p>}
        {s.options.map(o=><label key={o.level} className="check" title={t(o.evidence)}>
          <input type="checkbox" checked={s.levels.includes(o.level)} onChange={()=>toggle(s.entityId,"levels",o.level)}/>
          {t(o.level)} {s.date} · {o.groups==null?t("Size unknown"):t("Estimated rows")+" ≤ "+o.groups.toLocaleString()+" · "+o.reduction+"% "+t("reduction")+" · ~"+Math.ceil((o.bytes??0)/1024)+" KiB"}
          {o.recommended?" · "+t("Recommended"):""}
        </label>)}
        <p>{t("Use detail for other filters and drill-through.")}</p>
        <small>{s.excluded.join(", ")}</small>
      </details>)}
    </>}
  </fieldset>;
}

import { Children, cloneElement, isValidElement, useState, type ComponentProps, type ReactNode } from "react";
import { getCoreRowModel, getPaginationRowModel, useReactTable } from "@tanstack/react-table";
import { useTranslation } from "react-i18next";

// Preserve existing header, footer, row actions, cell formatting and React keys.
export function PagedTable({children,...props}: ComponentProps<"table">) {
  const {t}=useTranslation();
  const [pagination,setPagination]=useState({pageIndex:0,pageSize:25});
  const parts=Children.toArray(children);
  const bodies=parts.filter(x=>isValidElement(x)&&x.type==="tbody");
  const grouped=bodies.length>1;
  const data=grouped?bodies:Children.toArray(isValidElement<{children?:ReactNode}>(bodies[0])?bodies[0].props.children:null);
  const last=Math.max(0,Math.ceil(data.length/pagination.pageSize)-1);
  const pageIndex=Math.min(last,pagination.pageIndex);
  const table=useReactTable({
    data, columns:[], state:{pagination:{...pagination,pageIndex}},
    autoResetPageIndex:false, onPaginationChange:setPagination,
    getCoreRowModel:getCoreRowModel(), getPaginationRowModel:getPaginationRowModel()
  });
  if(data.length<=25 && pagination.pageSize>=25)return <table {...props}>{children}</table>;
  const visible=table.getRowModel().rows.map(r=>r.original);
  const start=pageIndex*pagination.pageSize;
  return <>
    <table {...props}>{parts.map(part=>{
      if(!isValidElement<{children?:ReactNode}>(part)||part.type!=="tbody")return part;
      if(grouped)return part===bodies[0]?visible:null;
      return cloneElement(part,{},visible);
    })}</table>
    <div className="grid-pages" role="group" aria-label={t("Table pages")}>
      <span aria-live="polite">{data.length?start+1:0}–{start+visible.length} / {data.length}</span>
      <select aria-label={t("Rows per page")} value={pagination.pageSize} onChange={e=>setPagination({pageIndex:0,pageSize:Number(e.target.value)})}>
        {[10,25,50,100].map(n=><option key={n}>{n}</option>)}
      </select>
      <button type="button" disabled={!pageIndex} onClick={()=>table.setPageIndex(pageIndex-1)}>{t("Previous")}</button>
      <span>{pageIndex+1} / {last+1}</span>
      <button type="button" disabled={pageIndex>=last} onClick={()=>table.setPageIndex(pageIndex+1)}>{t("Next")}</button>
    </div>
  </>;
}


WITH expected AS (
SELECT i,1+i%3 branch,date '2025-01-01'+(i%65) d,(i%977-35)::numeric/100 amount FROM generate_series(1,12000)i
), fact AS (SELECT * FROM warehouse."Fact_Shipments"),
days AS (SELECT branch,d,sum(amount),count(*) FROM expected GROUP BY 1,2),
months AS (SELECT branch,date_trunc('month',d)::date,sum(amount),count(*) FROM expected GROUP BY 1,2)
SELECT 'detail',count(*),sum("Freight_Amount_AED"),(SELECT count(*) FROM ((TABLE expected EXCEPT ALL TABLE fact) UNION ALL (TABLE fact EXCEPT ALL TABLE expected)) x) FROM fact
UNION ALL SELECT 'day',sum("Row_Count"),sum("Sum_Freight_Amount_AED"),(SELECT count(*) FROM ((TABLE days EXCEPT ALL TABLE warehouse."Agg_ShipmentsDay") UNION ALL (TABLE warehouse."Agg_ShipmentsDay" EXCEPT ALL TABLE days)) x) FROM warehouse."Agg_ShipmentsDay"
UNION ALL SELECT 'month',sum("Row_Count"),sum("Sum_Freight_Amount_AED"),(SELECT count(*) FROM ((TABLE months EXCEPT ALL TABLE warehouse."Agg_ShipmentsMonthly") UNION ALL (TABLE warehouse."Agg_ShipmentsMonthly" EXCEPT ALL TABLE months)) x) FROM warehouse."Agg_ShipmentsMonthly";

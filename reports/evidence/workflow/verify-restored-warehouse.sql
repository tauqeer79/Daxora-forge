-- Run with psql -X -v ON_ERROR_STOP=1 against the delivered PostgreSQL restore.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
DO $check$
BEGIN
    IF (SELECT count(*) FROM wh_payments."Fact_PaymentEvents") <> 9
       OR (SELECT sum("Payment_Amount") FROM wh_payments."Fact_PaymentEvents") IS DISTINCT FROM 46.50 THEN
        RAISE EXCEPTION 'Scheduled payments do not match the final independent balance';
    END IF;
    IF EXISTS (
        WITH expected(currency, amount) AS (VALUES ('EUR', 30.00), ('USD', 40.00)),
             actual(currency, amount) AS (
                 SELECT "Currency_Code"::text, sum("Paid_Amount") FROM wh_admission_live."Fact_TicketAdmission" GROUP BY 1)
        SELECT 1 FROM expected FULL JOIN actual USING (currency)
        WHERE expected.amount IS DISTINCT FROM actual.amount
    ) THEN RAISE EXCEPTION 'Admissions totals by currency differ'; END IF;
    IF (SELECT count(*) FROM wh_admission_live."Fact_TicketAdmission") <> 4
       OR (SELECT count(*) FROM wh_admission_live."Fact_WeatherProbeReading") <> 4
       OR (SELECT count(*) FROM wh_admission_live.daxora_warehouse_publications_v1 WHERE is_active) <> 1 THEN
        RAISE EXCEPTION 'Wrong serving version or row counts';
    END IF;
    IF (SELECT sum("Sum_Quantity") FROM wh_nw_aggregates."Agg_OrderLines") IS DISTINCT FROM 6036
       OR (SELECT sum("Row_Count") FROM wh_nw_aggregates."Agg_OrdersMonthly") IS DISTINCT FROM 100 THEN
        RAISE EXCEPTION 'Northwind aggregate reconciliation failed';
    END IF;
END $check$;
SELECT publication_id, validated_at FROM wh_admission_live.daxora_warehouse_publications_v1 WHERE is_active;
ROLLBACK;

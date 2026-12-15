--
-- PostgreSQL database dump
--

\restrict qBzfTofFfEWOyMAhuiIBb4FqjqvQhEvA4LOBOXsC4c7172StyYoT1vUkXlbntWb

-- Dumped from database version 18.6
-- Dumped by pg_dump version 18.6

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET transaction_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: dw_005ee2e2ee67; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dw_005ee2e2ee67;


--
-- Name: hr_005ee2e2ee67; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA hr_005ee2e2ee67;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_BenefitPaymentMonthly; Type: TABLE; Schema: dw_005ee2e2ee67; Owner: -
--

CREATE TABLE dw_005ee2e2ee67."Agg_BenefitPaymentMonthly" (
    "Unit" text,
    "Month" date,
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Agg_PayrollLineMonthly; Type: TABLE; Schema: dw_005ee2e2ee67; Owner: -
--

CREATE TABLE dw_005ee2e2ee67."Agg_PayrollLineMonthly" (
    "Cost_Centre" text,
    "Month" date,
    "Sum_Gross_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Calendar_Compensation; Type: TABLE; Schema: dw_005ee2e2ee67; Owner: -
--

CREATE TABLE dw_005ee2e2ee67."Calendar_Compensation" (
    "Calendar_Date" date NOT NULL,
    "Calendar_Year" integer NOT NULL,
    "Calendar_Quarter" integer NOT NULL,
    "Calendar_Month" integer NOT NULL,
    "Iso_Week_Year" integer NOT NULL,
    "Iso_Week" integer NOT NULL,
    "Iso_Weekday" integer NOT NULL
);


--
-- Name: Dim_Department; Type: TABLE; Schema: dw_005ee2e2ee67; Owner: -
--

CREATE TABLE dw_005ee2e2ee67."Dim_Department" (
    "Unit_Code" text NOT NULL,
    "Title" text
);


--
-- Name: Fact_BenefitPayment; Type: TABLE; Schema: dw_005ee2e2ee67; Owner: -
--

CREATE TABLE dw_005ee2e2ee67."Fact_BenefitPayment" (
    "Voucher" integer NOT NULL,
    "Unit" text,
    "Amount" numeric(18,2),
    "Paid_On" timestamp without time zone
);


--
-- Name: Fact_PayrollLine; Type: TABLE; Schema: dw_005ee2e2ee67; Owner: -
--

CREATE TABLE dw_005ee2e2ee67."Fact_PayrollLine" (
    "Slip" integer NOT NULL,
    "Cost_Centre" text,
    "Gross_Amount" numeric(18,2),
    "Payroll_Date" timestamp without time zone
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dw_005ee2e2ee67; Owner: -
--

CREATE TABLE dw_005ee2e2ee67.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dw_005ee2e2ee67; Owner: -
--

CREATE TABLE dw_005ee2e2ee67.daxora_load_ledger (
    fence_key text NOT NULL,
    load_key text NOT NULL,
    attempt_id text NOT NULL,
    epoch bigint NOT NULL,
    watermark text,
    rows_inserted bigint NOT NULL,
    rows_updated bigint NOT NULL,
    rows_deleted bigint NOT NULL,
    committed_at timestamp without time zone NOT NULL
);


--
-- Name: benefit_payment; Type: TABLE; Schema: hr_005ee2e2ee67; Owner: -
--

CREATE TABLE hr_005ee2e2ee67.benefit_payment (
    voucher integer NOT NULL,
    unit text,
    amount numeric(18,2),
    paid_on date
);


--
-- Name: department; Type: TABLE; Schema: hr_005ee2e2ee67; Owner: -
--

CREATE TABLE hr_005ee2e2ee67.department (
    unit_code text NOT NULL,
    title text
);


--
-- Name: payroll_line; Type: TABLE; Schema: hr_005ee2e2ee67; Owner: -
--

CREATE TABLE hr_005ee2e2ee67.payroll_line (
    slip integer NOT NULL,
    cost_centre text,
    gross_amount numeric(18,2),
    payroll_date date
);


--
-- Data for Name: Agg_BenefitPaymentMonthly; Type: TABLE DATA; Schema: dw_005ee2e2ee67; Owner: -
--

COPY dw_005ee2e2ee67."Agg_BenefitPaymentMonthly" ("Unit", "Month", "Sum_Amount", "Row_Count") FROM stdin;
N	2026-01-01	10.00	2
S	2026-01-01	7.00	1
\.


--
-- Data for Name: Agg_PayrollLineMonthly; Type: TABLE DATA; Schema: dw_005ee2e2ee67; Owner: -
--

COPY dw_005ee2e2ee67."Agg_PayrollLineMonthly" ("Cost_Centre", "Month", "Sum_Gross_Amount", "Row_Count") FROM stdin;
N	2025-12-01	1200.00	1
N	2026-01-01	700.00	1
S	2026-01-01	600.00	2
\.


--
-- Data for Name: Calendar_Compensation; Type: TABLE DATA; Schema: dw_005ee2e2ee67; Owner: -
--

COPY dw_005ee2e2ee67."Calendar_Compensation" ("Calendar_Date", "Calendar_Year", "Calendar_Quarter", "Calendar_Month", "Iso_Week_Year", "Iso_Week", "Iso_Weekday") FROM stdin;
2026-01-02	2026	1	1	2026	1	5
2025-12-29	2025	4	12	2026	1	1
2025-12-30	2025	4	12	2026	1	2
2025-12-31	2025	4	12	2026	1	3
2026-01-01	2026	1	1	2026	1	4
\.


--
-- Data for Name: Dim_Department; Type: TABLE DATA; Schema: dw_005ee2e2ee67; Owner: -
--

COPY dw_005ee2e2ee67."Dim_Department" ("Unit_Code", "Title") FROM stdin;
N	Nord
S	Sud
\.


--
-- Data for Name: Fact_BenefitPayment; Type: TABLE DATA; Schema: dw_005ee2e2ee67; Owner: -
--

COPY dw_005ee2e2ee67."Fact_BenefitPayment" ("Voucher", "Unit", "Amount", "Paid_On") FROM stdin;
41	N	12.25	2026-01-01 00:00:00
42	N	-2.25	2026-01-01 00:00:00
43	S	7.00	2026-01-02 00:00:00
\.


--
-- Data for Name: Fact_PayrollLine; Type: TABLE DATA; Schema: dw_005ee2e2ee67; Owner: -
--

COPY dw_005ee2e2ee67."Fact_PayrollLine" ("Slip", "Cost_Centre", "Gross_Amount", "Payroll_Date") FROM stdin;
81	N	1200.00	2025-12-29 00:00:00
82	N	700.00	2026-01-01 00:00:00
83	S	300.00	2026-01-01 00:00:00
84	S	300.00	2026-01-01 00:00:00
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dw_005ee2e2ee67; Owner: -
--

COPY dw_005ee2e2ee67.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
c1342b53cf0b450b9b7f7fd3dac644a6|dw_005ee2e2ee67.dim_department	639329281295295176	54001975f8b94d46b3816de9f14a4dce	2026-12-15 10:42:09.569785
70e96cee476c4b4dbdc6f244899b45bf|dw_005ee2e2ee67.fact_benefitpayment	639329281297917715	9e0aeee7ccf3461f8cce9867980aaa67	2026-12-15 10:42:09.926489
9b53aac43004478b9ff3206268bb2821|dw_005ee2e2ee67.agg_benefitpaymentmonthly	639329281301286780	15d17a6dc46e44c5bc34285f0e76a031	2026-12-15 10:42:10.274829
e1d9e042d44a41b383aa4ec7e318dec7|dw_005ee2e2ee67.fact_payrollline	639329281304599326	7b51530dc48842909d97eba39ac1a6ec	2026-12-15 10:42:10.560795
2d06ceb7faa048f0876ce3c364c2d1a1|dw_005ee2e2ee67.agg_payrolllinemonthly	639329281307339656	1510ef9dd3ba4775a781150ceb847f47	2026-12-15 10:42:10.901282
ffc29d163b1a4834804396f24a37a3cb|dw_005ee2e2ee67.calendar_compensation	639329281311082981	c97d48df17f34054b22cd0a857be6e09	2026-12-15 10:42:11.128666
0e88a7f9c5f941878ab969d112682c65|dw_005ee2e2ee67.calendar_compensation	639329281312875094	9278da967f0b4d08a795c26e0dc3998c	2026-12-15 10:42:11.312138
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dw_005ee2e2ee67; Owner: -
--

COPY dw_005ee2e2ee67.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
c1342b53cf0b450b9b7f7fd3dac644a6|dw_005ee2e2ee67.dim_department	a215da3c84dc4b998833c9b85f01eacf	a215da3c84dc4b998833c9b85f01eacf	639329281267049292	\N	2	0	0	2026-12-15 10:42:07.215048
70e96cee476c4b4dbdc6f244899b45bf|dw_005ee2e2ee67.fact_benefitpayment	58e4a6687e484ce480f89973147e2519	58e4a6687e484ce480f89973147e2519	639329281277757441	\N	3	0	0	2026-12-15 10:42:07.892198
9b53aac43004478b9ff3206268bb2821|dw_005ee2e2ee67.agg_benefitpaymentmonthly	d48e7f188df04e48ac29f06989cdbfca	d48e7f188df04e48ac29f06989cdbfca	639329281281025047	\N	2	0	0	2026-12-15 10:42:08.225886
e1d9e042d44a41b383aa4ec7e318dec7|dw_005ee2e2ee67.fact_payrollline	1cf474da93204688b5eb9a65dcfeae61	1cf474da93204688b5eb9a65dcfeae61	639329281283980652	\N	4	0	0	2026-12-15 10:42:08.526247
2d06ceb7faa048f0876ce3c364c2d1a1|dw_005ee2e2ee67.agg_payrolllinemonthly	d9d619c5c5494d96a1efc0fb46a9b3f1	d9d619c5c5494d96a1efc0fb46a9b3f1	639329281287211201	\N	3	0	0	2026-12-15 10:42:08.830995
ffc29d163b1a4834804396f24a37a3cb|dw_005ee2e2ee67.calendar_compensation	b3a583276e194498a164eaaf9d2e6f79	b3a583276e194498a164eaaf9d2e6f79	639329281289967812	\N	2	0	0	2026-12-15 10:42:09.031781
0e88a7f9c5f941878ab969d112682c65|dw_005ee2e2ee67.calendar_compensation	c370dcadf0df48fb9d879429ac23ef85	c370dcadf0df48fb9d879429ac23ef85	639329281292812096	\N	3	1	0	2026-12-15 10:42:09.311964
c1342b53cf0b450b9b7f7fd3dac644a6|dw_005ee2e2ee67.dim_department	54001975f8b94d46b3816de9f14a4dce	54001975f8b94d46b3816de9f14a4dce	639329281295295176	\N	0	2	0	2026-12-15 10:42:09.569785
70e96cee476c4b4dbdc6f244899b45bf|dw_005ee2e2ee67.fact_benefitpayment	9e0aeee7ccf3461f8cce9867980aaa67	9e0aeee7ccf3461f8cce9867980aaa67	639329281297917715	\N	3	0	0	2026-12-15 10:42:09.926489
9b53aac43004478b9ff3206268bb2821|dw_005ee2e2ee67.agg_benefitpaymentmonthly	15d17a6dc46e44c5bc34285f0e76a031	15d17a6dc46e44c5bc34285f0e76a031	639329281301286780	\N	2	0	0	2026-12-15 10:42:10.274829
e1d9e042d44a41b383aa4ec7e318dec7|dw_005ee2e2ee67.fact_payrollline	7b51530dc48842909d97eba39ac1a6ec	7b51530dc48842909d97eba39ac1a6ec	639329281304599326	\N	4	0	0	2026-12-15 10:42:10.560795
2d06ceb7faa048f0876ce3c364c2d1a1|dw_005ee2e2ee67.agg_payrolllinemonthly	1510ef9dd3ba4775a781150ceb847f47	1510ef9dd3ba4775a781150ceb847f47	639329281307339656	\N	3	0	0	2026-12-15 10:42:10.901282
ffc29d163b1a4834804396f24a37a3cb|dw_005ee2e2ee67.calendar_compensation	c97d48df17f34054b22cd0a857be6e09	c97d48df17f34054b22cd0a857be6e09	639329281311082981	\N	0	2	0	2026-12-15 10:42:11.128666
0e88a7f9c5f941878ab969d112682c65|dw_005ee2e2ee67.calendar_compensation	9278da967f0b4d08a795c26e0dc3998c	9278da967f0b4d08a795c26e0dc3998c	639329281312875094	\N	0	4	0	2026-12-15 10:42:11.312138
\.


--
-- Data for Name: benefit_payment; Type: TABLE DATA; Schema: hr_005ee2e2ee67; Owner: -
--

COPY hr_005ee2e2ee67.benefit_payment (voucher, unit, amount, paid_on) FROM stdin;
41	N	12.25	2026-01-01
42	N	-2.25	2026-01-01
43	S	7.00	2026-01-02
\.


--
-- Data for Name: department; Type: TABLE DATA; Schema: hr_005ee2e2ee67; Owner: -
--

COPY hr_005ee2e2ee67.department (unit_code, title) FROM stdin;
N	Nord
S	Sud
\.


--
-- Data for Name: payroll_line; Type: TABLE DATA; Schema: hr_005ee2e2ee67; Owner: -
--

COPY hr_005ee2e2ee67.payroll_line (slip, cost_centre, gross_amount, payroll_date) FROM stdin;
81	N	1200.00	2025-12-29
82	N	700.00	2026-01-01
83	S	300.00	2026-01-01
84	S	300.00	2026-01-01
\.


--
-- Name: Calendar_Compensation Calendar_Compensation_pkey; Type: CONSTRAINT; Schema: dw_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY dw_005ee2e2ee67."Calendar_Compensation"
    ADD CONSTRAINT "Calendar_Compensation_pkey" PRIMARY KEY ("Calendar_Date");


--
-- Name: Dim_Department Dim_Department_pkey; Type: CONSTRAINT; Schema: dw_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY dw_005ee2e2ee67."Dim_Department"
    ADD CONSTRAINT "Dim_Department_pkey" PRIMARY KEY ("Unit_Code");


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dw_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY dw_005ee2e2ee67.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dw_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY dw_005ee2e2ee67.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- Name: benefit_payment benefit_payment_pkey; Type: CONSTRAINT; Schema: hr_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY hr_005ee2e2ee67.benefit_payment
    ADD CONSTRAINT benefit_payment_pkey PRIMARY KEY (voucher);


--
-- Name: department department_pkey; Type: CONSTRAINT; Schema: hr_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY hr_005ee2e2ee67.department
    ADD CONSTRAINT department_pkey PRIMARY KEY (unit_code);


--
-- Name: payroll_line payroll_line_pkey; Type: CONSTRAINT; Schema: hr_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY hr_005ee2e2ee67.payroll_line
    ADD CONSTRAINT payroll_line_pkey PRIMARY KEY (slip);


--
-- Name: benefit_payment benefit_payment_unit_fkey; Type: FK CONSTRAINT; Schema: hr_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY hr_005ee2e2ee67.benefit_payment
    ADD CONSTRAINT benefit_payment_unit_fkey FOREIGN KEY (unit) REFERENCES hr_005ee2e2ee67.department(unit_code);


--
-- Name: payroll_line payroll_line_cost_centre_fkey; Type: FK CONSTRAINT; Schema: hr_005ee2e2ee67; Owner: -
--

ALTER TABLE ONLY hr_005ee2e2ee67.payroll_line
    ADD CONSTRAINT payroll_line_cost_centre_fkey FOREIGN KEY (cost_centre) REFERENCES hr_005ee2e2ee67.department(unit_code);


--
-- PostgreSQL database dump complete
--

\unrestrict qBzfTofFfEWOyMAhuiIBb4FqjqvQhEvA4LOBOXsC4c7172StyYoT1vUkXlbntWb


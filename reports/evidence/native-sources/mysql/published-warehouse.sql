--
-- PostgreSQL database dump
--

\restrict yk8H37345e2f5J85vWNtTXHo5x9T7f6w8z6kP3pQeb9452L9YqaKavmf9tsyYpl

-- Dumped from database version 16.16 (Ubuntu 16.16-0ubuntu0.24.04.1)
-- Dumped by pg_dump version 16.16 (Ubuntu 16.16-0ubuntu0.24.04.1)

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: native_dw_f34f19c68; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA native_dw_f34f19c68;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_InvoiceF34f19c68; Type: TABLE; Schema: native_dw_f34f19c68; Owner: -
--

CREATE TABLE native_dw_f34f19c68."Agg_InvoiceF34f19c68" (
    "Region_REF" integer,
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Dim_RegionF34f19c68; Type: TABLE; Schema: native_dw_f34f19c68; Owner: -
--

CREATE TABLE native_dw_f34f19c68."Dim_RegionF34f19c68" (
    "Region_ID" integer NOT NULL,
    "Description" character varying(60)
);


--
-- Name: Fact_InvoiceF34f19c68; Type: TABLE; Schema: native_dw_f34f19c68; Owner: -
--

CREATE TABLE native_dw_f34f19c68."Fact_InvoiceF34f19c68" (
    "Invoice_ID" integer NOT NULL,
    "Region_REF" integer,
    "Amount" numeric(12,2)
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: native_dw_f34f19c68; Owner: -
--

CREATE TABLE native_dw_f34f19c68.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: native_dw_f34f19c68; Owner: -
--

CREATE TABLE native_dw_f34f19c68.daxora_load_ledger (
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
-- Data for Name: Agg_InvoiceF34f19c68; Type: TABLE DATA; Schema: native_dw_f34f19c68; Owner: -
--

COPY native_dw_f34f19c68."Agg_InvoiceF34f19c68" ("Region_REF", "Sum_Amount", "Row_Count") FROM stdin;
1	11.50	2
2	8.00	2
\.


--
-- Data for Name: Dim_RegionF34f19c68; Type: TABLE DATA; Schema: native_dw_f34f19c68; Owner: -
--

COPY native_dw_f34f19c68."Dim_RegionF34f19c68" ("Region_ID", "Description") FROM stdin;
1	North
2	South
\.


--
-- Data for Name: Fact_InvoiceF34f19c68; Type: TABLE DATA; Schema: native_dw_f34f19c68; Owner: -
--

COPY native_dw_f34f19c68."Fact_InvoiceF34f19c68" ("Invoice_ID", "Region_REF", "Amount") FROM stdin;
11	1	13.50
12	1	-2.00
13	2	3.75
14	2	4.25
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: native_dw_f34f19c68; Owner: -
--

COPY native_dw_f34f19c68.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
43fc6113fec744f788d906d5fd3a45fa|native_dw_f34f19c68.dim_regionf34f19c68	639329283071026389	502e5b6e8d494dd6878b89417e88a575	2026-12-15 10:45:07.129992
96488ed042e2406d8f554ddc4180a1f1|native_dw_f34f19c68.fact_invoicef34f19c68	639329283072327434	bfc0c10f812248ac98e8efbc9ddafe7d	2026-12-15 10:45:07.276915
a1487b77551e4288b1b48f7173462baf|native_dw_f34f19c68.agg_invoicef34f19c68	639329283073553143	ebb4cd768cc6450396c53c291b60b53a	2026-12-15 10:45:07.386109
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: native_dw_f34f19c68; Owner: -
--

COPY native_dw_f34f19c68.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
43fc6113fec744f788d906d5fd3a45fa|native_dw_f34f19c68.dim_regionf34f19c68	0b92cad89e794b3cad93e99d5cfaf9b1	0b92cad89e794b3cad93e99d5cfaf9b1	639329283048416355	\N	2	0	0	2026-12-15 10:45:05.528107
96488ed042e2406d8f554ddc4180a1f1|native_dw_f34f19c68.fact_invoicef34f19c68	161466bcc61b47e6aee91d2ca79524f6	161466bcc61b47e6aee91d2ca79524f6	639329283062349042	\N	3	0	0	2026-12-15 10:45:06.284192
a1487b77551e4288b1b48f7173462baf|native_dw_f34f19c68.agg_invoicef34f19c68	07090c07d9ba40eeb51bf2aced4694d8	07090c07d9ba40eeb51bf2aced4694d8	639329283064316939	\N	2	0	0	2026-12-15 10:45:06.464713
43fc6113fec744f788d906d5fd3a45fa|native_dw_f34f19c68.dim_regionf34f19c68	b4cd73c698e54f8aa0037bf32071cba0	b4cd73c698e54f8aa0037bf32071cba0	639329283066599335	\N	0	2	0	2026-12-15 10:45:06.690597
96488ed042e2406d8f554ddc4180a1f1|native_dw_f34f19c68.fact_invoicef34f19c68	b0b78969a7c8419f9cc63b87cc5e2f75	b0b78969a7c8419f9cc63b87cc5e2f75	639329283067854035	\N	4	0	0	2026-12-15 10:45:06.813588
a1487b77551e4288b1b48f7173462baf|native_dw_f34f19c68.agg_invoicef34f19c68	5a60e7c6cc134d139c79a14b798a34a4	5a60e7c6cc134d139c79a14b798a34a4	639329283069247430	\N	2	0	0	2026-12-15 10:45:06.978832
43fc6113fec744f788d906d5fd3a45fa|native_dw_f34f19c68.dim_regionf34f19c68	502e5b6e8d494dd6878b89417e88a575	502e5b6e8d494dd6878b89417e88a575	639329283071026389	\N	0	2	0	2026-12-15 10:45:07.129992
96488ed042e2406d8f554ddc4180a1f1|native_dw_f34f19c68.fact_invoicef34f19c68	bfc0c10f812248ac98e8efbc9ddafe7d	bfc0c10f812248ac98e8efbc9ddafe7d	639329283072327434	\N	4	0	0	2026-12-15 10:45:07.276915
a1487b77551e4288b1b48f7173462baf|native_dw_f34f19c68.agg_invoicef34f19c68	ebb4cd768cc6450396c53c291b60b53a	ebb4cd768cc6450396c53c291b60b53a	639329283073553143	\N	2	0	0	2026-12-15 10:45:07.386109
\.


--
-- Name: Dim_RegionF34f19c68 Dim_RegionF34f19c68_pkey; Type: CONSTRAINT; Schema: native_dw_f34f19c68; Owner: -
--

ALTER TABLE ONLY native_dw_f34f19c68."Dim_RegionF34f19c68"
    ADD CONSTRAINT "Dim_RegionF34f19c68_pkey" PRIMARY KEY ("Region_ID");


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: native_dw_f34f19c68; Owner: -
--

ALTER TABLE ONLY native_dw_f34f19c68.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: native_dw_f34f19c68; Owner: -
--

ALTER TABLE ONLY native_dw_f34f19c68.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- PostgreSQL database dump complete
--

\unrestrict yk8H37345e2f5J85vWNtTXHo5x9T7f6w8z6kP3pQeb9452L9YqaKavmf9tsyYpl


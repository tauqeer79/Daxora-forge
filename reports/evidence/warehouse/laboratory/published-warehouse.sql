--
-- PostgreSQL database dump
--

\restrict fCWeWbgUfJ3bM1szQjsAJZJceMQ7SXWThuhX9aom8xrlbfijZ1mkXHI9b1BYfpv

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
-- Name: dw_ffd7937a1d1b; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dw_ffd7937a1d1b;


--
-- Name: src_ffd7937a1d1b; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA src_ffd7937a1d1b;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_AssayMonthly; Type: TABLE; Schema: dw_ffd7937a1d1b; Owner: -
--

CREATE TABLE dw_ffd7937a1d1b."Agg_AssayMonthly" (
    "Month" date,
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Fact_Assay; Type: TABLE; Schema: dw_ffd7937a1d1b; Owner: -
--

CREATE TABLE dw_ffd7937a1d1b."Fact_Assay" (
    "Event_Id" integer NOT NULL,
    "Amount" numeric(16,2),
    "Revision" integer,
    "Posted_On" timestamp without time zone
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dw_ffd7937a1d1b; Owner: -
--

CREATE TABLE dw_ffd7937a1d1b.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dw_ffd7937a1d1b; Owner: -
--

CREATE TABLE dw_ffd7937a1d1b.daxora_load_ledger (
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
-- Name: assay; Type: TABLE; Schema: src_ffd7937a1d1b; Owner: -
--

CREATE TABLE src_ffd7937a1d1b.assay (
    event_id integer NOT NULL,
    amount numeric(16,2),
    revision integer,
    posted_on date
);


--
-- Name: COLUMN assay.amount; Type: COMMENT; Schema: src_ffd7937a1d1b; Owner: -
--

COMMENT ON COLUMN src_ffd7937a1d1b.assay.amount IS 'Signed transaction amount';


--
-- Data for Name: Agg_AssayMonthly; Type: TABLE DATA; Schema: dw_ffd7937a1d1b; Owner: -
--

COPY dw_ffd7937a1d1b."Agg_AssayMonthly" ("Month", "Sum_Amount", "Row_Count") FROM stdin;
2025-01-01	120.00	10
2024-12-01	7.50	1
\.


--
-- Data for Name: Fact_Assay; Type: TABLE DATA; Schema: dw_ffd7937a1d1b; Owner: -
--

COPY dw_ffd7937a1d1b."Fact_Assay" ("Event_Id", "Amount", "Revision", "Posted_On") FROM stdin;
2	21.50	2	2025-01-03 00:00:00
3	3.75	3	2025-01-04 00:00:00
4	-4.00	4	2025-01-05 00:00:00
5	5.00	5	2025-01-06 00:00:00
6	10.25	6	2025-01-07 00:00:00
7	0.25	7	2025-01-08 00:00:00
8	12.00	8	2025-01-09 00:00:00
9	50.00	9	2025-01-10 00:00:00
10	1.00	10	2025-01-11 00:00:00
1	20.25	11	2025-01-02 00:00:00
11	7.50	12	2024-12-01 00:00:00
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dw_ffd7937a1d1b; Owner: -
--

COPY dw_ffd7937a1d1b.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
64bf1c93e9bc4d26845a22bc37f73403|dw_ffd7937a1d1b.fact_assay	639329280011455216	a81950116891423383c27e86c25ab381	2026-12-15 10:40:01.457363
a922dca91515451da07b81dfe1561a6e|dw_ffd7937a1d1b.fact_assay	639329280028320327	681696e846ad4e02838b2f39617afa37	2026-12-15 10:40:02.863399
ad5ac87886ea44e89a7f38efd428646c|dw_ffd7937a1d1b.agg_assaymonthly	639329280030512620	462ddad6ed0f45ba9452b7d7439c75f3	2026-12-15 10:40:03.076315
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dw_ffd7937a1d1b; Owner: -
--

COPY dw_ffd7937a1d1b.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
64bf1c93e9bc4d26845a22bc37f73403|dw_ffd7937a1d1b.fact_assay	a81950116891423383c27e86c25ab381	a81950116891423383c27e86c25ab381	639329280011455216	\N	10	0	0	2026-12-15 10:40:01.457363
ad5ac87886ea44e89a7f38efd428646c|dw_ffd7937a1d1b.agg_assaymonthly	0035c7e529ca4504853aaaa0244febf8	0035c7e529ca4504853aaaa0244febf8	639329280019207403	\N	1	0	0	2026-12-15 10:40:01.993705
a922dca91515451da07b81dfe1561a6e|dw_ffd7937a1d1b.fact_assay	ac308016c29741bfad438504f03bcd22	ac308016c29741bfad438504f03bcd22	639329280023494049	10	0	10	0	2026-12-15 10:40:02.377829
a922dca91515451da07b81dfe1561a6e|dw_ffd7937a1d1b.fact_assay	afcf6e1f91304040b0b04d2eca6b0c21	afcf6e1f91304040b0b04d2eca6b0c21	639329280025940551	12	1	1	0	2026-12-15 10:40:02.634704
a922dca91515451da07b81dfe1561a6e|dw_ffd7937a1d1b.fact_assay	681696e846ad4e02838b2f39617afa37	681696e846ad4e02838b2f39617afa37	639329280028320327	12	0	0	0	2026-12-15 10:40:02.863399
ad5ac87886ea44e89a7f38efd428646c|dw_ffd7937a1d1b.agg_assaymonthly	462ddad6ed0f45ba9452b7d7439c75f3	462ddad6ed0f45ba9452b7d7439c75f3	639329280030512620	\N	2	0	0	2026-12-15 10:40:03.076315
\.


--
-- Data for Name: assay; Type: TABLE DATA; Schema: src_ffd7937a1d1b; Owner: -
--

COPY src_ffd7937a1d1b.assay (event_id, amount, revision, posted_on) FROM stdin;
2	21.50	2	2025-01-03
3	3.75	3	2025-01-04
4	-4.00	4	2025-01-05
5	5.00	5	2025-01-06
6	10.25	6	2025-01-07
7	0.25	7	2025-01-08
8	12.00	8	2025-01-09
9	50.00	9	2025-01-10
10	1.00	10	2025-01-11
1	20.25	11	2025-01-02
11	7.50	12	2024-12-01
\.


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dw_ffd7937a1d1b; Owner: -
--

ALTER TABLE ONLY dw_ffd7937a1d1b.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dw_ffd7937a1d1b; Owner: -
--

ALTER TABLE ONLY dw_ffd7937a1d1b.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- Name: assay assay_pkey; Type: CONSTRAINT; Schema: src_ffd7937a1d1b; Owner: -
--

ALTER TABLE ONLY src_ffd7937a1d1b.assay
    ADD CONSTRAINT assay_pkey PRIMARY KEY (event_id);


--
-- PostgreSQL database dump complete
--

\unrestrict fCWeWbgUfJ3bM1szQjsAJZJceMQ7SXWThuhX9aom8xrlbfijZ1mkXHI9b1BYfpv


--
-- PostgreSQL database dump
--

\restrict BD0zfP6T91m80zVbWcaHtP8Q1D5uzQf8uuPHGjLjZhRs5telUHLRXjqJvKHSFQi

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
-- Name: dw_747b5eb11a33; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dw_747b5eb11a33;


--
-- Name: src_747b5eb11a33; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA src_747b5eb11a33;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_PostingMonthly; Type: TABLE; Schema: dw_747b5eb11a33; Owner: -
--

CREATE TABLE dw_747b5eb11a33."Agg_PostingMonthly" (
    "Currency_Code" text,
    "Month" date,
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Fact_Posting; Type: TABLE; Schema: dw_747b5eb11a33; Owner: -
--

CREATE TABLE dw_747b5eb11a33."Fact_Posting" (
    "Event_Id" integer NOT NULL,
    "Amount" numeric(16,2),
    "Revision" integer,
    "Posted_On" timestamp without time zone,
    "Currency_Code" text
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dw_747b5eb11a33; Owner: -
--

CREATE TABLE dw_747b5eb11a33.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dw_747b5eb11a33; Owner: -
--

CREATE TABLE dw_747b5eb11a33.daxora_load_ledger (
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
-- Name: posting; Type: TABLE; Schema: src_747b5eb11a33; Owner: -
--

CREATE TABLE src_747b5eb11a33.posting (
    event_id integer NOT NULL,
    amount numeric(16,2),
    revision integer,
    posted_on date,
    currency_code text
);


--
-- Name: COLUMN posting.amount; Type: COMMENT; Schema: src_747b5eb11a33; Owner: -
--

COMMENT ON COLUMN src_747b5eb11a33.posting.amount IS 'Signed transaction amount';


--
-- Data for Name: Agg_PostingMonthly; Type: TABLE DATA; Schema: dw_747b5eb11a33; Owner: -
--

COPY dw_747b5eb11a33."Agg_PostingMonthly" ("Currency_Code", "Month", "Sum_Amount", "Row_Count") FROM stdin;
USD	2025-01-01	40.75	5
EUR	2025-01-01	79.25	5
\N	2024-12-01	7.50	1
\.


--
-- Data for Name: Fact_Posting; Type: TABLE DATA; Schema: dw_747b5eb11a33; Owner: -
--

COPY dw_747b5eb11a33."Fact_Posting" ("Event_Id", "Amount", "Revision", "Posted_On", "Currency_Code") FROM stdin;
2	21.50	2	2025-01-03 00:00:00	USD
3	3.75	3	2025-01-04 00:00:00	EUR
4	-4.00	4	2025-01-05 00:00:00	USD
5	5.00	5	2025-01-06 00:00:00	EUR
6	10.25	6	2025-01-07 00:00:00	USD
7	0.25	7	2025-01-08 00:00:00	EUR
8	12.00	8	2025-01-09 00:00:00	USD
9	50.00	9	2025-01-10 00:00:00	EUR
10	1.00	10	2025-01-11 00:00:00	USD
1	20.25	11	2025-01-02 00:00:00	EUR
11	7.50	12	2024-12-01 00:00:00	\N
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dw_747b5eb11a33; Owner: -
--

COPY dw_747b5eb11a33.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
8528eca29a884ab3868682bad34933f8|dw_747b5eb11a33.fact_posting	639329281195970051	58a8e5d53dda4031ac6ee269c7104d9d	2026-12-15 10:41:59.909471
655a70195c8d4905a372c53c69388af1|dw_747b5eb11a33.fact_posting	639329281212717819	dab2c069a38043b4876763a19a3d5188	2026-12-15 10:42:01.29907
468caf59471543d79dc3d495f071cc0f|dw_747b5eb11a33.agg_postingmonthly	639329281214585659	fbe92653b9af4f65b8fa4fd097fab732	2026-12-15 10:42:01.479452
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dw_747b5eb11a33; Owner: -
--

COPY dw_747b5eb11a33.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
8528eca29a884ab3868682bad34933f8|dw_747b5eb11a33.fact_posting	58a8e5d53dda4031ac6ee269c7104d9d	58a8e5d53dda4031ac6ee269c7104d9d	639329281195970051	\N	10	0	0	2026-12-15 10:41:59.909471
468caf59471543d79dc3d495f071cc0f|dw_747b5eb11a33.agg_postingmonthly	fd83ec7b4ff8491eb5a63cb3cbc87fe7	fd83ec7b4ff8491eb5a63cb3cbc87fe7	639329281204091285	\N	2	0	0	2026-12-15 10:42:00.480963
655a70195c8d4905a372c53c69388af1|dw_747b5eb11a33.fact_posting	a4e85050add6476d8150ac3eb06b257f	a4e85050add6476d8150ac3eb06b257f	639329281208464659	10	0	10	0	2026-12-15 10:42:00.869517
655a70195c8d4905a372c53c69388af1|dw_747b5eb11a33.fact_posting	fafe234e749d4d41949cf24e0f7f2728	fafe234e749d4d41949cf24e0f7f2728	639329281210504041	12	1	1	0	2026-12-15 10:42:01.089528
655a70195c8d4905a372c53c69388af1|dw_747b5eb11a33.fact_posting	dab2c069a38043b4876763a19a3d5188	dab2c069a38043b4876763a19a3d5188	639329281212717819	12	0	0	0	2026-12-15 10:42:01.29907
468caf59471543d79dc3d495f071cc0f|dw_747b5eb11a33.agg_postingmonthly	fbe92653b9af4f65b8fa4fd097fab732	fbe92653b9af4f65b8fa4fd097fab732	639329281214585659	\N	3	0	0	2026-12-15 10:42:01.479452
\.


--
-- Data for Name: posting; Type: TABLE DATA; Schema: src_747b5eb11a33; Owner: -
--

COPY src_747b5eb11a33.posting (event_id, amount, revision, posted_on, currency_code) FROM stdin;
2	21.50	2	2025-01-03	USD
3	3.75	3	2025-01-04	EUR
4	-4.00	4	2025-01-05	USD
5	5.00	5	2025-01-06	EUR
6	10.25	6	2025-01-07	USD
7	0.25	7	2025-01-08	EUR
8	12.00	8	2025-01-09	USD
9	50.00	9	2025-01-10	EUR
10	1.00	10	2025-01-11	USD
1	20.25	11	2025-01-02	EUR
11	7.50	12	2024-12-01	\N
\.


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dw_747b5eb11a33; Owner: -
--

ALTER TABLE ONLY dw_747b5eb11a33.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dw_747b5eb11a33; Owner: -
--

ALTER TABLE ONLY dw_747b5eb11a33.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- Name: posting posting_pkey; Type: CONSTRAINT; Schema: src_747b5eb11a33; Owner: -
--

ALTER TABLE ONLY src_747b5eb11a33.posting
    ADD CONSTRAINT posting_pkey PRIMARY KEY (event_id);


--
-- PostgreSQL database dump complete
--

\unrestrict BD0zfP6T91m80zVbWcaHtP8Q1D5uzQf8uuPHGjLjZhRs5telUHLRXjqJvKHSFQi


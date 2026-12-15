--
-- PostgreSQL database dump
--

\restrict W7Rb4KCr4utj2w6awDa2ZULY61afscgpmQ9M4AlPGOOCUfbEULof045kOevZQdn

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
-- Name: dremio_dw_cce04cdad6; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dremio_dw_cce04cdad6;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Fact_Receivables; Type: TABLE; Schema: dremio_dw_cce04cdad6; Owner: -
--

CREATE TABLE dremio_dw_cce04cdad6."Fact_Receivables" (
    "Invoice_Id" integer,
    "Amount" numeric(12,2),
    "Posted_On" date
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dremio_dw_cce04cdad6; Owner: -
--

CREATE TABLE dremio_dw_cce04cdad6.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dremio_dw_cce04cdad6; Owner: -
--

CREATE TABLE dremio_dw_cce04cdad6.daxora_load_ledger (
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
-- Data for Name: Fact_Receivables; Type: TABLE DATA; Schema: dremio_dw_cce04cdad6; Owner: -
--

COPY dremio_dw_cce04cdad6."Fact_Receivables" ("Invoice_Id", "Amount", "Posted_On") FROM stdin;
11	12.50	2025-05-01
12	-2.00	2025-05-01
13	3.75	2025-06-01
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dremio_dw_cce04cdad6; Owner: -
--

COPY dremio_dw_cce04cdad6.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
d3a498b7f8954c8fa2aefc5b37e55911|dremio_dw_cce04cdad6.fact_receivables	639329283177175203	a60db91be6ff43528a24a56368f497eb	2026-12-15 10:45:18.10632
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dremio_dw_cce04cdad6; Owner: -
--

COPY dremio_dw_cce04cdad6.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
d3a498b7f8954c8fa2aefc5b37e55911|dremio_dw_cce04cdad6.fact_receivables	e6713c02b3b5496dafcf4749503bef32	e6713c02b3b5496dafcf4749503bef32	639329283165138852	\N	3	0	0	2026-12-15 10:45:17.312176
d3a498b7f8954c8fa2aefc5b37e55911|dremio_dw_cce04cdad6.fact_receivables	a60db91be6ff43528a24a56368f497eb	a60db91be6ff43528a24a56368f497eb	639329283177175203	\N	3	0	0	2026-12-15 10:45:18.10632
\.


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dremio_dw_cce04cdad6; Owner: -
--

ALTER TABLE ONLY dremio_dw_cce04cdad6.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dremio_dw_cce04cdad6; Owner: -
--

ALTER TABLE ONLY dremio_dw_cce04cdad6.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- PostgreSQL database dump complete
--

\unrestrict W7Rb4KCr4utj2w6awDa2ZULY61afscgpmQ9M4AlPGOOCUfbEULof045kOevZQdn


--
-- PostgreSQL database dump
--

\restrict h3eoXpNiqITkhurX6K1WSe520D2P9O9ztyPmmOjlVuZSPD2k0z7tHbOlssiBrSe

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
-- Name: native_dw_dc252a98d; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA native_dw_dc252a98d;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_InvoiceDc252a98d; Type: TABLE; Schema: native_dw_dc252a98d; Owner: -
--

CREATE TABLE native_dw_dc252a98d."Agg_InvoiceDc252a98d" (
    "Region_REF" numeric(38,10),
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Dim_RegionDc252a98d; Type: TABLE; Schema: native_dw_dc252a98d; Owner: -
--

CREATE TABLE native_dw_dc252a98d."Dim_RegionDc252a98d" (
    "Region_ID" numeric(38,10) NOT NULL,
    "Description" character varying(60)
);


--
-- Name: Fact_InvoiceDc252a98d; Type: TABLE; Schema: native_dw_dc252a98d; Owner: -
--

CREATE TABLE native_dw_dc252a98d."Fact_InvoiceDc252a98d" (
    "Invoice_ID" numeric(38,10) NOT NULL,
    "Region_REF" numeric(38,10),
    "Amount" numeric(12,2)
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: native_dw_dc252a98d; Owner: -
--

CREATE TABLE native_dw_dc252a98d.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: native_dw_dc252a98d; Owner: -
--

CREATE TABLE native_dw_dc252a98d.daxora_load_ledger (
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
-- Data for Name: Agg_InvoiceDc252a98d; Type: TABLE DATA; Schema: native_dw_dc252a98d; Owner: -
--

COPY native_dw_dc252a98d."Agg_InvoiceDc252a98d" ("Region_REF", "Sum_Amount", "Row_Count") FROM stdin;
1.0000000000	11.50	2
2.0000000000	8.00	2
\.


--
-- Data for Name: Dim_RegionDc252a98d; Type: TABLE DATA; Schema: native_dw_dc252a98d; Owner: -
--

COPY native_dw_dc252a98d."Dim_RegionDc252a98d" ("Region_ID", "Description") FROM stdin;
1.0000000000	North
2.0000000000	South
\.


--
-- Data for Name: Fact_InvoiceDc252a98d; Type: TABLE DATA; Schema: native_dw_dc252a98d; Owner: -
--

COPY native_dw_dc252a98d."Fact_InvoiceDc252a98d" ("Invoice_ID", "Region_REF", "Amount") FROM stdin;
11.0000000000	1.0000000000	13.50
12.0000000000	1.0000000000	-2.00
13.0000000000	2.0000000000	3.75
14.0000000000	2.0000000000	4.25
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: native_dw_dc252a98d; Owner: -
--

COPY native_dw_dc252a98d.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
306c3154fc98451a95bff1563566688c|native_dw_dc252a98d.dim_regiondc252a98d	639329282989868926	2ed222cf1acd427f9e67d23dd0ff6cc9	2026-12-15 10:44:59.005877
e085c56622b74ac3bce589957b6f214b|native_dw_dc252a98d.fact_invoicedc252a98d	639329282990950722	86bc311a788a49f594eed597f735f7e4	2026-12-15 10:44:59.120962
5765751871b645859c4f305a32b1838d|native_dw_dc252a98d.agg_invoicedc252a98d	639329282991827016	c7e0c99cb2ca47af8ec847e055b25673	2026-12-15 10:44:59.215262
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: native_dw_dc252a98d; Owner: -
--

COPY native_dw_dc252a98d.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
306c3154fc98451a95bff1563566688c|native_dw_dc252a98d.dim_regiondc252a98d	b1e0d3d62b60473ca5816e9d005006b6	b1e0d3d62b60473ca5816e9d005006b6	639329282971909360	\N	2	0	0	2026-12-15 10:44:57.676283
e085c56622b74ac3bce589957b6f214b|native_dw_dc252a98d.fact_invoicedc252a98d	802e42aed8154ecb92873e1511cd04d5	802e42aed8154ecb92873e1511cd04d5	639329282981324079	\N	3	0	0	2026-12-15 10:44:58.28162
5765751871b645859c4f305a32b1838d|native_dw_dc252a98d.agg_invoicedc252a98d	22b6d963c0ab403cbc826559b932fa05	22b6d963c0ab403cbc826559b932fa05	639329282984136986	\N	2	0	0	2026-12-15 10:44:58.450896
306c3154fc98451a95bff1563566688c|native_dw_dc252a98d.dim_regiondc252a98d	72ba361b5ea24f4ebfd148c6fc0e1af1	72ba361b5ea24f4ebfd148c6fc0e1af1	639329282986251016	\N	0	2	0	2026-12-15 10:44:58.675956
e085c56622b74ac3bce589957b6f214b|native_dw_dc252a98d.fact_invoicedc252a98d	de15b31268df4f3fb05e10b3528ff7ba	de15b31268df4f3fb05e10b3528ff7ba	639329282987641973	\N	4	0	0	2026-12-15 10:44:58.786497
5765751871b645859c4f305a32b1838d|native_dw_dc252a98d.agg_invoicedc252a98d	5c51871b174d47f6ae97d03960548e3b	5c51871b174d47f6ae97d03960548e3b	639329282988711020	\N	2	0	0	2026-12-15 10:44:58.900319
306c3154fc98451a95bff1563566688c|native_dw_dc252a98d.dim_regiondc252a98d	2ed222cf1acd427f9e67d23dd0ff6cc9	2ed222cf1acd427f9e67d23dd0ff6cc9	639329282989868926	\N	0	2	0	2026-12-15 10:44:59.005877
e085c56622b74ac3bce589957b6f214b|native_dw_dc252a98d.fact_invoicedc252a98d	86bc311a788a49f594eed597f735f7e4	86bc311a788a49f594eed597f735f7e4	639329282990950722	\N	4	0	0	2026-12-15 10:44:59.120962
5765751871b645859c4f305a32b1838d|native_dw_dc252a98d.agg_invoicedc252a98d	c7e0c99cb2ca47af8ec847e055b25673	c7e0c99cb2ca47af8ec847e055b25673	639329282991827016	\N	2	0	0	2026-12-15 10:44:59.215262
\.


--
-- Name: Dim_RegionDc252a98d Dim_RegionDc252a98d_pkey; Type: CONSTRAINT; Schema: native_dw_dc252a98d; Owner: -
--

ALTER TABLE ONLY native_dw_dc252a98d."Dim_RegionDc252a98d"
    ADD CONSTRAINT "Dim_RegionDc252a98d_pkey" PRIMARY KEY ("Region_ID");


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: native_dw_dc252a98d; Owner: -
--

ALTER TABLE ONLY native_dw_dc252a98d.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: native_dw_dc252a98d; Owner: -
--

ALTER TABLE ONLY native_dw_dc252a98d.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- PostgreSQL database dump complete
--

\unrestrict h3eoXpNiqITkhurX6K1WSe520D2P9O9ztyPmmOjlVuZSPD2k0z7tHbOlssiBrSe


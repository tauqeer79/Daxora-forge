--
-- PostgreSQL database dump
--

\restrict tIj0YEtW0xi2IR6vaEdShdkT3P7fnJ2g0SwGwu5caDXlxOqBlTojXNN7PpReiKc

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
-- Name: dw_cd0f6cd0f2ab; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dw_cd0f6cd0f2ab;


--
-- Name: src_cd0f6cd0f2ab; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA src_cd0f6cd0f2ab;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_ReceiptMonthly; Type: TABLE; Schema: dw_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE dw_cd0f6cd0f2ab."Agg_ReceiptMonthly" (
    "Article_Ref" integer,
    "Depot_Ref" integer,
    "Supplier_Ref" integer,
    "Month" date,
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Dim_Article; Type: TABLE; Schema: dw_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE dw_cd0f6cd0f2ab."Dim_Article" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Depot; Type: TABLE; Schema: dw_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE dw_cd0f6cd0f2ab."Dim_Depot" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Supplier; Type: TABLE; Schema: dw_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE dw_cd0f6cd0f2ab."Dim_Supplier" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Fact_Receipt; Type: TABLE; Schema: dw_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE dw_cd0f6cd0f2ab."Fact_Receipt" (
    "Event_Id" integer NOT NULL,
    "Amount" numeric(16,2),
    "Revision" integer,
    "Posted_On" timestamp without time zone,
    "Supplier_Ref" integer,
    "Depot_Ref" integer,
    "Article_Ref" integer
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dw_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE dw_cd0f6cd0f2ab.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dw_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE dw_cd0f6cd0f2ab.daxora_load_ledger (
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
-- Name: article; Type: TABLE; Schema: src_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE src_cd0f6cd0f2ab.article (
    id integer NOT NULL,
    label text
);


--
-- Name: depot; Type: TABLE; Schema: src_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE src_cd0f6cd0f2ab.depot (
    id integer NOT NULL,
    label text
);


--
-- Name: receipt; Type: TABLE; Schema: src_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE src_cd0f6cd0f2ab.receipt (
    event_id integer NOT NULL,
    amount numeric(16,2),
    revision integer,
    posted_on date,
    supplier_ref integer,
    depot_ref integer,
    article_ref integer
);


--
-- Name: COLUMN receipt.amount; Type: COMMENT; Schema: src_cd0f6cd0f2ab; Owner: -
--

COMMENT ON COLUMN src_cd0f6cd0f2ab.receipt.amount IS 'Signed transaction amount';


--
-- Name: supplier; Type: TABLE; Schema: src_cd0f6cd0f2ab; Owner: -
--

CREATE TABLE src_cd0f6cd0f2ab.supplier (
    id integer NOT NULL,
    label text
);


--
-- Data for Name: Agg_ReceiptMonthly; Type: TABLE DATA; Schema: dw_cd0f6cd0f2ab; Owner: -
--

COPY dw_cd0f6cd0f2ab."Agg_ReceiptMonthly" ("Article_Ref", "Depot_Ref", "Supplier_Ref", "Month", "Sum_Amount", "Row_Count") FROM stdin;
302	202	102	2025-01-01	21.75	2
303	203	103	2025-01-01	15.75	2
304	204	104	2025-01-01	46.00	2
305	205	105	2025-01-01	6.00	2
301	201	101	2025-01-01	30.50	2
\N	\N	\N	2024-12-01	7.50	1
\.


--
-- Data for Name: Dim_Article; Type: TABLE DATA; Schema: dw_cd0f6cd0f2ab; Owner: -
--

COPY dw_cd0f6cd0f2ab."Dim_Article" ("Id", "Label") FROM stdin;
301	Area 1
302	Area 2
303	Area 3
304	Area 4
305	Area 5
\.


--
-- Data for Name: Dim_Depot; Type: TABLE DATA; Schema: dw_cd0f6cd0f2ab; Owner: -
--

COPY dw_cd0f6cd0f2ab."Dim_Depot" ("Id", "Label") FROM stdin;
201	Area 1
202	Area 2
203	Area 3
204	Area 4
205	Area 5
\.


--
-- Data for Name: Dim_Supplier; Type: TABLE DATA; Schema: dw_cd0f6cd0f2ab; Owner: -
--

COPY dw_cd0f6cd0f2ab."Dim_Supplier" ("Id", "Label") FROM stdin;
101	Area 1
102	Area 2
103	Area 3
104	Area 4
105	Area 5
\.


--
-- Data for Name: Fact_Receipt; Type: TABLE DATA; Schema: dw_cd0f6cd0f2ab; Owner: -
--

COPY dw_cd0f6cd0f2ab."Fact_Receipt" ("Event_Id", "Amount", "Revision", "Posted_On", "Supplier_Ref", "Depot_Ref", "Article_Ref") FROM stdin;
2	21.50	2	2025-01-03 00:00:00	102	202	302
3	3.75	3	2025-01-04 00:00:00	103	203	303
4	-4.00	4	2025-01-05 00:00:00	104	204	304
5	5.00	5	2025-01-06 00:00:00	105	205	305
6	10.25	6	2025-01-07 00:00:00	101	201	301
7	0.25	7	2025-01-08 00:00:00	102	202	302
8	12.00	8	2025-01-09 00:00:00	103	203	303
9	50.00	9	2025-01-10 00:00:00	104	204	304
10	1.00	10	2025-01-11 00:00:00	105	205	305
1	20.25	11	2025-01-02 00:00:00	101	201	301
11	7.50	12	2024-12-01 00:00:00	\N	\N	\N
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dw_cd0f6cd0f2ab; Owner: -
--

COPY dw_cd0f6cd0f2ab.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
c655df62a07c44509613e5951b2bd197|dw_cd0f6cd0f2ab.dim_supplier	639329280207438723	38598812a50b43549d06625c102ed227	2026-12-15 10:40:21.115212
56d9713abc6a457bbffe8da1d03ddbb6|dw_cd0f6cd0f2ab.dim_depot	639329280216534815	95abc101e9f244109426c34556388252	2026-12-15 10:40:21.682055
05cbfb6d6bde42f3bf396098b50023a6|dw_cd0f6cd0f2ab.dim_article	639329280218695128	03408ffdad9b4186ac7d2cf7fb441573	2026-12-15 10:40:21.888651
bf1f3478794a472782ce6dc0dcc5a0f6|dw_cd0f6cd0f2ab.fact_receipt	639329280220972402	49dd83925e524eb3ab3d59995505234f	2026-12-15 10:40:22.5276
095d6009062842af98353784de775c00|dw_cd0f6cd0f2ab.fact_receipt	639329280252861815	be347461987843e988ba6ff656b90024	2026-12-15 10:40:25.623723
72983676d7ae45ec9506d48921d87f96|dw_cd0f6cd0f2ab.agg_receiptmonthly	639329280258534657	127476951d944d9f953d856f92c91c00	2026-12-15 10:40:26.279234
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dw_cd0f6cd0f2ab; Owner: -
--

COPY dw_cd0f6cd0f2ab.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
c655df62a07c44509613e5951b2bd197|dw_cd0f6cd0f2ab.dim_supplier	38598812a50b43549d06625c102ed227	38598812a50b43549d06625c102ed227	639329280207438723	\N	5	0	0	2026-12-15 10:40:21.115212
56d9713abc6a457bbffe8da1d03ddbb6|dw_cd0f6cd0f2ab.dim_depot	95abc101e9f244109426c34556388252	95abc101e9f244109426c34556388252	639329280216534815	\N	5	0	0	2026-12-15 10:40:21.682055
05cbfb6d6bde42f3bf396098b50023a6|dw_cd0f6cd0f2ab.dim_article	03408ffdad9b4186ac7d2cf7fb441573	03408ffdad9b4186ac7d2cf7fb441573	639329280218695128	\N	5	0	0	2026-12-15 10:40:21.888651
bf1f3478794a472782ce6dc0dcc5a0f6|dw_cd0f6cd0f2ab.fact_receipt	49dd83925e524eb3ab3d59995505234f	49dd83925e524eb3ab3d59995505234f	639329280220972402	\N	10	0	0	2026-12-15 10:40:22.5276
72983676d7ae45ec9506d48921d87f96|dw_cd0f6cd0f2ab.agg_receiptmonthly	f0b85f4ccd784bed836c9b01c971c5f5	f0b85f4ccd784bed836c9b01c971c5f5	639329280227470282	\N	5	0	0	2026-12-15 10:40:23.212072
095d6009062842af98353784de775c00|dw_cd0f6cd0f2ab.fact_receipt	e6cf28503bbc420797d23d359f8710c9	e6cf28503bbc420797d23d359f8710c9	639329280241239203	10	0	10	0	2026-12-15 10:40:24.538358
095d6009062842af98353784de775c00|dw_cd0f6cd0f2ab.fact_receipt	32dedf6d8ad846a5abdb5d56358b8215	32dedf6d8ad846a5abdb5d56358b8215	639329280247408499	12	1	1	0	2026-12-15 10:40:25.070977
095d6009062842af98353784de775c00|dw_cd0f6cd0f2ab.fact_receipt	be347461987843e988ba6ff656b90024	be347461987843e988ba6ff656b90024	639329280252861815	12	0	0	0	2026-12-15 10:40:25.623723
72983676d7ae45ec9506d48921d87f96|dw_cd0f6cd0f2ab.agg_receiptmonthly	127476951d944d9f953d856f92c91c00	127476951d944d9f953d856f92c91c00	639329280258534657	\N	6	0	0	2026-12-15 10:40:26.279234
\.


--
-- Data for Name: article; Type: TABLE DATA; Schema: src_cd0f6cd0f2ab; Owner: -
--

COPY src_cd0f6cd0f2ab.article (id, label) FROM stdin;
301	Area 1
302	Area 2
303	Area 3
304	Area 4
305	Area 5
\.


--
-- Data for Name: depot; Type: TABLE DATA; Schema: src_cd0f6cd0f2ab; Owner: -
--

COPY src_cd0f6cd0f2ab.depot (id, label) FROM stdin;
201	Area 1
202	Area 2
203	Area 3
204	Area 4
205	Area 5
\.


--
-- Data for Name: receipt; Type: TABLE DATA; Schema: src_cd0f6cd0f2ab; Owner: -
--

COPY src_cd0f6cd0f2ab.receipt (event_id, amount, revision, posted_on, supplier_ref, depot_ref, article_ref) FROM stdin;
2	21.50	2	2025-01-03	102	202	302
3	3.75	3	2025-01-04	103	203	303
4	-4.00	4	2025-01-05	104	204	304
5	5.00	5	2025-01-06	105	205	305
6	10.25	6	2025-01-07	101	201	301
7	0.25	7	2025-01-08	102	202	302
8	12.00	8	2025-01-09	103	203	303
9	50.00	9	2025-01-10	104	204	304
10	1.00	10	2025-01-11	105	205	305
1	20.25	11	2025-01-02	101	201	301
11	7.50	12	2024-12-01	\N	\N	\N
\.


--
-- Data for Name: supplier; Type: TABLE DATA; Schema: src_cd0f6cd0f2ab; Owner: -
--

COPY src_cd0f6cd0f2ab.supplier (id, label) FROM stdin;
101	Area 1
102	Area 2
103	Area 3
104	Area 4
105	Area 5
\.


--
-- Name: Dim_Article Dim_Article_pkey; Type: CONSTRAINT; Schema: dw_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY dw_cd0f6cd0f2ab."Dim_Article"
    ADD CONSTRAINT "Dim_Article_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Depot Dim_Depot_pkey; Type: CONSTRAINT; Schema: dw_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY dw_cd0f6cd0f2ab."Dim_Depot"
    ADD CONSTRAINT "Dim_Depot_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Supplier Dim_Supplier_pkey; Type: CONSTRAINT; Schema: dw_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY dw_cd0f6cd0f2ab."Dim_Supplier"
    ADD CONSTRAINT "Dim_Supplier_pkey" PRIMARY KEY ("Id");


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dw_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY dw_cd0f6cd0f2ab.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dw_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY dw_cd0f6cd0f2ab.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- Name: article article_pkey; Type: CONSTRAINT; Schema: src_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY src_cd0f6cd0f2ab.article
    ADD CONSTRAINT article_pkey PRIMARY KEY (id);


--
-- Name: depot depot_pkey; Type: CONSTRAINT; Schema: src_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY src_cd0f6cd0f2ab.depot
    ADD CONSTRAINT depot_pkey PRIMARY KEY (id);


--
-- Name: receipt receipt_pkey; Type: CONSTRAINT; Schema: src_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY src_cd0f6cd0f2ab.receipt
    ADD CONSTRAINT receipt_pkey PRIMARY KEY (event_id);


--
-- Name: supplier supplier_pkey; Type: CONSTRAINT; Schema: src_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY src_cd0f6cd0f2ab.supplier
    ADD CONSTRAINT supplier_pkey PRIMARY KEY (id);


--
-- Name: receipt receipt_article_ref_fkey; Type: FK CONSTRAINT; Schema: src_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY src_cd0f6cd0f2ab.receipt
    ADD CONSTRAINT receipt_article_ref_fkey FOREIGN KEY (article_ref) REFERENCES src_cd0f6cd0f2ab.article(id);


--
-- Name: receipt receipt_depot_ref_fkey; Type: FK CONSTRAINT; Schema: src_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY src_cd0f6cd0f2ab.receipt
    ADD CONSTRAINT receipt_depot_ref_fkey FOREIGN KEY (depot_ref) REFERENCES src_cd0f6cd0f2ab.depot(id);


--
-- Name: receipt receipt_supplier_ref_fkey; Type: FK CONSTRAINT; Schema: src_cd0f6cd0f2ab; Owner: -
--

ALTER TABLE ONLY src_cd0f6cd0f2ab.receipt
    ADD CONSTRAINT receipt_supplier_ref_fkey FOREIGN KEY (supplier_ref) REFERENCES src_cd0f6cd0f2ab.supplier(id);


--
-- PostgreSQL database dump complete
--

\unrestrict tIj0YEtW0xi2IR6vaEdShdkT3P7fnJ2g0SwGwu5caDXlxOqBlTojXNN7PpReiKc


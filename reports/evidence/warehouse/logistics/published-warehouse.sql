--
-- PostgreSQL database dump
--

\restrict branh2iVu9Bgmh2B47FkGkPKCXv035i9bvKQp3igf36oCJJok5UaKishJR4Y6E2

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
-- Name: dw_fc7b01133d41; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dw_fc7b01133d41;


--
-- Name: src_fc7b01133d41; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA src_fc7b01133d41;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_ChargeMonthly; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Agg_ChargeMonthly" (
    "Carrier_Ref" integer,
    "Contract_Ref" integer,
    "Customer_Ref" integer,
    "Depot_Ref" integer,
    "Route_Ref" integer,
    "Service_Ref" integer,
    "Terminal_Ref" integer,
    "Vehicle_Ref" integer,
    "Zone_Ref" integer,
    "Month" date,
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Dim_Carrier; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Carrier" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Contract; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Contract" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Customer; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Customer" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Depot; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Depot" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Route; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Route" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Service; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Service" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Terminal; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Terminal" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Vehicle; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Vehicle" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Zone; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Dim_Zone" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Fact_Charge; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41."Fact_Charge" (
    "Event_Id" integer NOT NULL,
    "Amount" numeric(16,2),
    "Revision" integer,
    "Posted_On" timestamp without time zone,
    "Carrier_Ref" integer,
    "Depot_Ref" integer,
    "Route_Ref" integer,
    "Customer_Ref" integer,
    "Contract_Ref" integer,
    "Zone_Ref" integer,
    "Vehicle_Ref" integer,
    "Service_Ref" integer,
    "Terminal_Ref" integer
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dw_fc7b01133d41; Owner: -
--

CREATE TABLE dw_fc7b01133d41.daxora_load_ledger (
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
-- Name: carrier; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.carrier (
    id integer NOT NULL,
    label text
);


--
-- Name: charge; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.charge (
    event_id integer NOT NULL,
    amount numeric(16,2),
    revision integer,
    posted_on date,
    carrier_ref integer,
    depot_ref integer,
    route_ref integer,
    customer_ref integer,
    contract_ref integer,
    zone_ref integer,
    vehicle_ref integer,
    service_ref integer,
    terminal_ref integer
);


--
-- Name: COLUMN charge.amount; Type: COMMENT; Schema: src_fc7b01133d41; Owner: -
--

COMMENT ON COLUMN src_fc7b01133d41.charge.amount IS 'Signed transaction amount';


--
-- Name: contract; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.contract (
    id integer NOT NULL,
    label text
);


--
-- Name: customer; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.customer (
    id integer NOT NULL,
    label text
);


--
-- Name: depot; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.depot (
    id integer NOT NULL,
    label text
);


--
-- Name: route; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.route (
    id integer NOT NULL,
    label text
);


--
-- Name: service; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.service (
    id integer NOT NULL,
    label text
);


--
-- Name: terminal; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.terminal (
    id integer NOT NULL,
    label text
);


--
-- Name: vehicle; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.vehicle (
    id integer NOT NULL,
    label text
);


--
-- Name: zone; Type: TABLE; Schema: src_fc7b01133d41; Owner: -
--

CREATE TABLE src_fc7b01133d41.zone (
    id integer NOT NULL,
    label text
);


--
-- Data for Name: Agg_ChargeMonthly; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Agg_ChargeMonthly" ("Carrier_Ref", "Contract_Ref", "Customer_Ref", "Depot_Ref", "Route_Ref", "Service_Ref", "Terminal_Ref", "Vehicle_Ref", "Zone_Ref", "Month", "Sum_Amount", "Row_Count") FROM stdin;
102	502	402	202	302	802	902	702	602	2025-01-01	21.75	2
103	503	403	203	303	803	903	703	603	2025-01-01	15.75	2
104	504	404	204	304	804	904	704	604	2025-01-01	46.00	2
105	505	405	205	305	805	905	705	605	2025-01-01	6.00	2
101	501	401	201	301	801	901	701	601	2025-01-01	30.50	2
\N	\N	\N	\N	\N	\N	\N	\N	\N	2024-12-01	7.50	1
\.


--
-- Data for Name: Dim_Carrier; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Carrier" ("Id", "Label") FROM stdin;
101	Area 1
102	Area 2
103	Area 3
104	Area 4
105	Area 5
\.


--
-- Data for Name: Dim_Contract; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Contract" ("Id", "Label") FROM stdin;
501	Area 1
502	Area 2
503	Area 3
504	Area 4
505	Area 5
\.


--
-- Data for Name: Dim_Customer; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Customer" ("Id", "Label") FROM stdin;
401	Area 1
402	Area 2
403	Area 3
404	Area 4
405	Area 5
\.


--
-- Data for Name: Dim_Depot; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Depot" ("Id", "Label") FROM stdin;
201	Area 1
202	Area 2
203	Area 3
204	Area 4
205	Area 5
\.


--
-- Data for Name: Dim_Route; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Route" ("Id", "Label") FROM stdin;
301	Area 1
302	Area 2
303	Area 3
304	Area 4
305	Area 5
\.


--
-- Data for Name: Dim_Service; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Service" ("Id", "Label") FROM stdin;
801	Area 1
802	Area 2
803	Area 3
804	Area 4
805	Area 5
\.


--
-- Data for Name: Dim_Terminal; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Terminal" ("Id", "Label") FROM stdin;
901	Area 1
902	Area 2
903	Area 3
904	Area 4
905	Area 5
\.


--
-- Data for Name: Dim_Vehicle; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Vehicle" ("Id", "Label") FROM stdin;
701	Area 1
702	Area 2
703	Area 3
704	Area 4
705	Area 5
\.


--
-- Data for Name: Dim_Zone; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Dim_Zone" ("Id", "Label") FROM stdin;
601	Area 1
602	Area 2
603	Area 3
604	Area 4
605	Area 5
\.


--
-- Data for Name: Fact_Charge; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41."Fact_Charge" ("Event_Id", "Amount", "Revision", "Posted_On", "Carrier_Ref", "Depot_Ref", "Route_Ref", "Customer_Ref", "Contract_Ref", "Zone_Ref", "Vehicle_Ref", "Service_Ref", "Terminal_Ref") FROM stdin;
2	21.50	2	2025-01-03 00:00:00	102	202	302	402	502	602	702	802	902
3	3.75	3	2025-01-04 00:00:00	103	203	303	403	503	603	703	803	903
4	-4.00	4	2025-01-05 00:00:00	104	204	304	404	504	604	704	804	904
5	5.00	5	2025-01-06 00:00:00	105	205	305	405	505	605	705	805	905
6	10.25	6	2025-01-07 00:00:00	101	201	301	401	501	601	701	801	901
7	0.25	7	2025-01-08 00:00:00	102	202	302	402	502	602	702	802	902
8	12.00	8	2025-01-09 00:00:00	103	203	303	403	503	603	703	803	903
9	50.00	9	2025-01-10 00:00:00	104	204	304	404	504	604	704	804	904
10	1.00	10	2025-01-11 00:00:00	105	205	305	405	505	605	705	805	905
1	20.25	11	2025-01-02 00:00:00	101	201	301	401	501	601	701	801	901
11	7.50	12	2024-12-01 00:00:00	\N	\N	\N	\N	\N	\N	\N	\N	\N
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
a8fcaf00a2844c269b94b3293af123a9|dw_fc7b01133d41.dim_carrier	639329280333305408	76abf89af3584ab59c62301a07094e68	2026-12-15 10:40:33.621672
573d4d839e2944bdaf6180b01cf76b2c|dw_fc7b01133d41.dim_depot	639329280341265260	3a7835c53e1b4d3bb9bcc1deac810f88	2026-12-15 10:40:34.152509
d2f3ff4980634f5eb24df244694415a3|dw_fc7b01133d41.dim_route	639329280343264234	c6ed3e5afbe042929a8d76e1052ce6b0	2026-12-15 10:40:34.346637
e112231fee17454596ae609d0b92f458|dw_fc7b01133d41.dim_customer	639329280345054536	c605965b4ff842ce83cacdc426bfd160	2026-12-15 10:40:34.528273
1eb419befbad4cc3b0bb7cabc7e019b9|dw_fc7b01133d41.dim_contract	639329280346823710	16ecc7e0745f4f3c8162af2b1de63d44	2026-12-15 10:40:34.721812
c17d2dc2b9f648de94d3f6dfd457b6a0|dw_fc7b01133d41.dim_zone	639329280348676199	a9da99162d2c4d7c91c232ed774d346d	2026-12-15 10:40:34.88805
8994216789dd45f2b4c53330de16e1a0|dw_fc7b01133d41.dim_vehicle	639329280350420792	1dd4d7c1bbd14f9f99b56f13259bedb1	2026-12-15 10:40:35.070959
bcd872e4f82047fcb94e9908721966d0|dw_fc7b01133d41.dim_service	639329280352075237	d6219fd21e8a4cc78c0f949f616c79be	2026-12-15 10:40:35.226153
f72e4ea59ab341ec92973581b2557edf|dw_fc7b01133d41.dim_terminal	639329280353994323	b4a139466ffc40c384c3c93a344fce80	2026-12-15 10:40:35.418985
c49e1087b110467d9c24f57997191cef|dw_fc7b01133d41.fact_charge	639329280355547028	7bdbb1d124ba4518b61113b6cb875a68	2026-12-15 10:40:36.313572
8192e6f4ad9c4042a806aca32b6b55bb|dw_fc7b01133d41.fact_charge	639329280405823443	2a8f1e29fbaf43a7977b4e4198071ec5	2026-12-15 10:40:41.395514
a8156bb7a1ae42d6979bb7bebbfb6d73|dw_fc7b01133d41.agg_chargemonthly	639329280415590480	230541a6bff74973bf36045de3008869	2026-12-15 10:40:42.424041
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dw_fc7b01133d41; Owner: -
--

COPY dw_fc7b01133d41.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
a8fcaf00a2844c269b94b3293af123a9|dw_fc7b01133d41.dim_carrier	76abf89af3584ab59c62301a07094e68	76abf89af3584ab59c62301a07094e68	639329280333305408	\N	5	0	0	2026-12-15 10:40:33.621672
573d4d839e2944bdaf6180b01cf76b2c|dw_fc7b01133d41.dim_depot	3a7835c53e1b4d3bb9bcc1deac810f88	3a7835c53e1b4d3bb9bcc1deac810f88	639329280341265260	\N	5	0	0	2026-12-15 10:40:34.152509
d2f3ff4980634f5eb24df244694415a3|dw_fc7b01133d41.dim_route	c6ed3e5afbe042929a8d76e1052ce6b0	c6ed3e5afbe042929a8d76e1052ce6b0	639329280343264234	\N	5	0	0	2026-12-15 10:40:34.346637
e112231fee17454596ae609d0b92f458|dw_fc7b01133d41.dim_customer	c605965b4ff842ce83cacdc426bfd160	c605965b4ff842ce83cacdc426bfd160	639329280345054536	\N	5	0	0	2026-12-15 10:40:34.528273
1eb419befbad4cc3b0bb7cabc7e019b9|dw_fc7b01133d41.dim_contract	16ecc7e0745f4f3c8162af2b1de63d44	16ecc7e0745f4f3c8162af2b1de63d44	639329280346823710	\N	5	0	0	2026-12-15 10:40:34.721812
c17d2dc2b9f648de94d3f6dfd457b6a0|dw_fc7b01133d41.dim_zone	a9da99162d2c4d7c91c232ed774d346d	a9da99162d2c4d7c91c232ed774d346d	639329280348676199	\N	5	0	0	2026-12-15 10:40:34.88805
8994216789dd45f2b4c53330de16e1a0|dw_fc7b01133d41.dim_vehicle	1dd4d7c1bbd14f9f99b56f13259bedb1	1dd4d7c1bbd14f9f99b56f13259bedb1	639329280350420792	\N	5	0	0	2026-12-15 10:40:35.070959
bcd872e4f82047fcb94e9908721966d0|dw_fc7b01133d41.dim_service	d6219fd21e8a4cc78c0f949f616c79be	d6219fd21e8a4cc78c0f949f616c79be	639329280352075237	\N	5	0	0	2026-12-15 10:40:35.226153
f72e4ea59ab341ec92973581b2557edf|dw_fc7b01133d41.dim_terminal	b4a139466ffc40c384c3c93a344fce80	b4a139466ffc40c384c3c93a344fce80	639329280353994323	\N	5	0	0	2026-12-15 10:40:35.418985
c49e1087b110467d9c24f57997191cef|dw_fc7b01133d41.fact_charge	7bdbb1d124ba4518b61113b6cb875a68	7bdbb1d124ba4518b61113b6cb875a68	639329280355547028	\N	10	0	0	2026-12-15 10:40:36.313572
a8156bb7a1ae42d6979bb7bebbfb6d73|dw_fc7b01133d41.agg_chargemonthly	74d65c01c1cb486e95626fe486bbe8b8	74d65c01c1cb486e95626fe486bbe8b8	639329280365028920	\N	5	0	0	2026-12-15 10:40:37.251353
8192e6f4ad9c4042a806aca32b6b55bb|dw_fc7b01133d41.fact_charge	ca5259c16dba4a77a3e848d26416c981	ca5259c16dba4a77a3e848d26416c981	639329280386198483	10	0	10	0	2026-12-15 10:40:39.487828
8192e6f4ad9c4042a806aca32b6b55bb|dw_fc7b01133d41.fact_charge	9647f831cd094db3b40b033573be5335	9647f831cd094db3b40b033573be5335	639329280396935308	12	1	1	0	2026-12-15 10:40:40.422124
8192e6f4ad9c4042a806aca32b6b55bb|dw_fc7b01133d41.fact_charge	2a8f1e29fbaf43a7977b4e4198071ec5	2a8f1e29fbaf43a7977b4e4198071ec5	639329280405823443	12	0	0	0	2026-12-15 10:40:41.395514
a8156bb7a1ae42d6979bb7bebbfb6d73|dw_fc7b01133d41.agg_chargemonthly	230541a6bff74973bf36045de3008869	230541a6bff74973bf36045de3008869	639329280415590480	\N	6	0	0	2026-12-15 10:40:42.424041
\.


--
-- Data for Name: carrier; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.carrier (id, label) FROM stdin;
101	Area 1
102	Area 2
103	Area 3
104	Area 4
105	Area 5
\.


--
-- Data for Name: charge; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.charge (event_id, amount, revision, posted_on, carrier_ref, depot_ref, route_ref, customer_ref, contract_ref, zone_ref, vehicle_ref, service_ref, terminal_ref) FROM stdin;
2	21.50	2	2025-01-03	102	202	302	402	502	602	702	802	902
3	3.75	3	2025-01-04	103	203	303	403	503	603	703	803	903
4	-4.00	4	2025-01-05	104	204	304	404	504	604	704	804	904
5	5.00	5	2025-01-06	105	205	305	405	505	605	705	805	905
6	10.25	6	2025-01-07	101	201	301	401	501	601	701	801	901
7	0.25	7	2025-01-08	102	202	302	402	502	602	702	802	902
8	12.00	8	2025-01-09	103	203	303	403	503	603	703	803	903
9	50.00	9	2025-01-10	104	204	304	404	504	604	704	804	904
10	1.00	10	2025-01-11	105	205	305	405	505	605	705	805	905
1	20.25	11	2025-01-02	101	201	301	401	501	601	701	801	901
11	7.50	12	2024-12-01	\N	\N	\N	\N	\N	\N	\N	\N	\N
\.


--
-- Data for Name: contract; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.contract (id, label) FROM stdin;
501	Area 1
502	Area 2
503	Area 3
504	Area 4
505	Area 5
\.


--
-- Data for Name: customer; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.customer (id, label) FROM stdin;
401	Area 1
402	Area 2
403	Area 3
404	Area 4
405	Area 5
\.


--
-- Data for Name: depot; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.depot (id, label) FROM stdin;
201	Area 1
202	Area 2
203	Area 3
204	Area 4
205	Area 5
\.


--
-- Data for Name: route; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.route (id, label) FROM stdin;
301	Area 1
302	Area 2
303	Area 3
304	Area 4
305	Area 5
\.


--
-- Data for Name: service; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.service (id, label) FROM stdin;
801	Area 1
802	Area 2
803	Area 3
804	Area 4
805	Area 5
\.


--
-- Data for Name: terminal; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.terminal (id, label) FROM stdin;
901	Area 1
902	Area 2
903	Area 3
904	Area 4
905	Area 5
\.


--
-- Data for Name: vehicle; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.vehicle (id, label) FROM stdin;
701	Area 1
702	Area 2
703	Area 3
704	Area 4
705	Area 5
\.


--
-- Data for Name: zone; Type: TABLE DATA; Schema: src_fc7b01133d41; Owner: -
--

COPY src_fc7b01133d41.zone (id, label) FROM stdin;
601	Area 1
602	Area 2
603	Area 3
604	Area 4
605	Area 5
\.


--
-- Name: Dim_Carrier Dim_Carrier_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Carrier"
    ADD CONSTRAINT "Dim_Carrier_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Contract Dim_Contract_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Contract"
    ADD CONSTRAINT "Dim_Contract_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Customer Dim_Customer_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Customer"
    ADD CONSTRAINT "Dim_Customer_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Depot Dim_Depot_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Depot"
    ADD CONSTRAINT "Dim_Depot_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Route Dim_Route_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Route"
    ADD CONSTRAINT "Dim_Route_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Service Dim_Service_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Service"
    ADD CONSTRAINT "Dim_Service_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Terminal Dim_Terminal_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Terminal"
    ADD CONSTRAINT "Dim_Terminal_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Vehicle Dim_Vehicle_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Vehicle"
    ADD CONSTRAINT "Dim_Vehicle_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Zone Dim_Zone_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41."Dim_Zone"
    ADD CONSTRAINT "Dim_Zone_pkey" PRIMARY KEY ("Id");


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dw_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY dw_fc7b01133d41.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- Name: carrier carrier_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.carrier
    ADD CONSTRAINT carrier_pkey PRIMARY KEY (id);


--
-- Name: charge charge_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_pkey PRIMARY KEY (event_id);


--
-- Name: contract contract_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.contract
    ADD CONSTRAINT contract_pkey PRIMARY KEY (id);


--
-- Name: customer customer_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.customer
    ADD CONSTRAINT customer_pkey PRIMARY KEY (id);


--
-- Name: depot depot_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.depot
    ADD CONSTRAINT depot_pkey PRIMARY KEY (id);


--
-- Name: route route_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.route
    ADD CONSTRAINT route_pkey PRIMARY KEY (id);


--
-- Name: service service_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.service
    ADD CONSTRAINT service_pkey PRIMARY KEY (id);


--
-- Name: terminal terminal_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.terminal
    ADD CONSTRAINT terminal_pkey PRIMARY KEY (id);


--
-- Name: vehicle vehicle_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.vehicle
    ADD CONSTRAINT vehicle_pkey PRIMARY KEY (id);


--
-- Name: zone zone_pkey; Type: CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.zone
    ADD CONSTRAINT zone_pkey PRIMARY KEY (id);


--
-- Name: charge charge_carrier_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_carrier_ref_fkey FOREIGN KEY (carrier_ref) REFERENCES src_fc7b01133d41.carrier(id);


--
-- Name: charge charge_contract_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_contract_ref_fkey FOREIGN KEY (contract_ref) REFERENCES src_fc7b01133d41.contract(id);


--
-- Name: charge charge_customer_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_customer_ref_fkey FOREIGN KEY (customer_ref) REFERENCES src_fc7b01133d41.customer(id);


--
-- Name: charge charge_depot_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_depot_ref_fkey FOREIGN KEY (depot_ref) REFERENCES src_fc7b01133d41.depot(id);


--
-- Name: charge charge_route_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_route_ref_fkey FOREIGN KEY (route_ref) REFERENCES src_fc7b01133d41.route(id);


--
-- Name: charge charge_service_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_service_ref_fkey FOREIGN KEY (service_ref) REFERENCES src_fc7b01133d41.service(id);


--
-- Name: charge charge_terminal_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_terminal_ref_fkey FOREIGN KEY (terminal_ref) REFERENCES src_fc7b01133d41.terminal(id);


--
-- Name: charge charge_vehicle_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_vehicle_ref_fkey FOREIGN KEY (vehicle_ref) REFERENCES src_fc7b01133d41.vehicle(id);


--
-- Name: charge charge_zone_ref_fkey; Type: FK CONSTRAINT; Schema: src_fc7b01133d41; Owner: -
--

ALTER TABLE ONLY src_fc7b01133d41.charge
    ADD CONSTRAINT charge_zone_ref_fkey FOREIGN KEY (zone_ref) REFERENCES src_fc7b01133d41.zone(id);


--
-- PostgreSQL database dump complete
--

\unrestrict branh2iVu9Bgmh2B47FkGkPKCXv035i9bvKQp3igf36oCJJok5UaKishJR4Y6E2


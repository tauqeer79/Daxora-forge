--
-- PostgreSQL database dump
--

\restrict LbTFJ4PSPQbvoowqWhN9iPpBAJEmmKYGeJXGMEhj4Hdavb9q3lpdOmx0iB4WKPZ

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
-- Name: dw_e435ecd0709f; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dw_e435ecd0709f;


--
-- Name: inventory_e435ecd0709f; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA inventory_e435ecd0709f;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_DailyPositionMonthly; Type: TABLE; Schema: dw_e435ecd0709f; Owner: -
--

CREATE TABLE dw_e435ecd0709f."Agg_DailyPositionMonthly" (
    "Sku" text NOT NULL,
    "Month" date,
    "Row_Count" bigint NOT NULL
);


--
-- Name: Agg_InspectionMonthly; Type: TABLE; Schema: dw_e435ecd0709f; Owner: -
--

CREATE TABLE dw_e435ecd0709f."Agg_InspectionMonthly" (
    "Sku" text NOT NULL,
    "Month" date,
    "Row_Count" bigint NOT NULL
);


--
-- Name: Dim_Component; Type: TABLE; Schema: dw_e435ecd0709f; Owner: -
--

CREATE TABLE dw_e435ecd0709f."Dim_Component" (
    "Sku" text NOT NULL,
    "Description" text
);


--
-- Name: Fact_DailyPosition; Type: TABLE; Schema: dw_e435ecd0709f; Owner: -
--

CREATE TABLE dw_e435ecd0709f."Fact_DailyPosition" (
    "Sku" text NOT NULL,
    "As_Of" timestamp without time zone NOT NULL,
    "Quantity" numeric(12,2)
);


--
-- Name: Fact_Inspection; Type: TABLE; Schema: dw_e435ecd0709f; Owner: -
--

CREATE TABLE dw_e435ecd0709f."Fact_Inspection" (
    "Sku" text NOT NULL,
    "Inspected_On" timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dw_e435ecd0709f; Owner: -
--

CREATE TABLE dw_e435ecd0709f.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dw_e435ecd0709f; Owner: -
--

CREATE TABLE dw_e435ecd0709f.daxora_load_ledger (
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
-- Name: component; Type: TABLE; Schema: inventory_e435ecd0709f; Owner: -
--

CREATE TABLE inventory_e435ecd0709f.component (
    sku text NOT NULL,
    description text
);


--
-- Name: daily_position; Type: TABLE; Schema: inventory_e435ecd0709f; Owner: -
--

CREATE TABLE inventory_e435ecd0709f.daily_position (
    sku text NOT NULL,
    as_of date NOT NULL,
    quantity numeric(12,2)
);


--
-- Name: inspection; Type: TABLE; Schema: inventory_e435ecd0709f; Owner: -
--

CREATE TABLE inventory_e435ecd0709f.inspection (
    sku text NOT NULL,
    inspected_on date NOT NULL
);


--
-- Data for Name: Agg_DailyPositionMonthly; Type: TABLE DATA; Schema: dw_e435ecd0709f; Owner: -
--

COPY dw_e435ecd0709f."Agg_DailyPositionMonthly" ("Sku", "Month", "Row_Count") FROM stdin;
 A	2025-12-01	2
A 	2025-12-01	2
\.


--
-- Data for Name: Agg_InspectionMonthly; Type: TABLE DATA; Schema: dw_e435ecd0709f; Owner: -
--

COPY dw_e435ecd0709f."Agg_InspectionMonthly" ("Sku", "Month", "Row_Count") FROM stdin;
 A	2025-12-01	2
A 	2025-12-01	1
\.


--
-- Data for Name: Dim_Component; Type: TABLE DATA; Schema: dw_e435ecd0709f; Owner: -
--

COPY dw_e435ecd0709f."Dim_Component" ("Sku", "Description") FROM stdin;
 A	Replacement plates for workshop
A 	Replacement pins for inspection
\.


--
-- Data for Name: Fact_DailyPosition; Type: TABLE DATA; Schema: dw_e435ecd0709f; Owner: -
--

COPY dw_e435ecd0709f."Fact_DailyPosition" ("Sku", "As_Of", "Quantity") FROM stdin;
 A	2025-12-30 00:00:00	12.00
A 	2025-12-30 00:00:00	4.00
 A	2025-12-31 00:00:00	10.00
A 	2025-12-31 00:00:00	7.00
\.


--
-- Data for Name: Fact_Inspection; Type: TABLE DATA; Schema: dw_e435ecd0709f; Owner: -
--

COPY dw_e435ecd0709f."Fact_Inspection" ("Sku", "Inspected_On") FROM stdin;
 A	2025-12-30 00:00:00
 A	2025-12-31 00:00:00
A 	2025-12-31 00:00:00
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dw_e435ecd0709f; Owner: -
--

COPY dw_e435ecd0709f.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
d583b13b11064013bf5487051c8595e4|dw_e435ecd0709f.dim_component	639329281362103543	955389eda21c45ba9e4418def51f16b8	2026-12-15 10:42:16.593561
1d981a9922c344f7882137687e66473a|dw_e435ecd0709f.fact_dailyposition	639329281371158653	4e84f31fe3de44a4b4be11052a332b7a	2026-12-15 10:42:17.239696
fdce97360872454fb3771ff31cb45df8|dw_e435ecd0709f.agg_dailypositionmonthly	639329281374815313	fdcb2e9011044e58b7df4dde95de6852	2026-12-15 10:42:17.621837
114e68003f0f442e846fa2c3f40b07e6|dw_e435ecd0709f.fact_inspection	639329281378422161	c06d1de52c114cdd8f81b6a501f93396	2026-12-15 10:42:18.056398
902912298b8c4d38b6554851d147afb9|dw_e435ecd0709f.agg_inspectionmonthly	639329281382180541	04f834f9f8df4901a183de7b3ada8ee1	2026-12-15 10:42:18.405221
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dw_e435ecd0709f; Owner: -
--

COPY dw_e435ecd0709f.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
d583b13b11064013bf5487051c8595e4|dw_e435ecd0709f.dim_component	955389eda21c45ba9e4418def51f16b8	955389eda21c45ba9e4418def51f16b8	639329281362103543	\N	2	0	0	2026-12-15 10:42:16.593561
1d981a9922c344f7882137687e66473a|dw_e435ecd0709f.fact_dailyposition	4e84f31fe3de44a4b4be11052a332b7a	4e84f31fe3de44a4b4be11052a332b7a	639329281371158653	\N	4	0	0	2026-12-15 10:42:17.239696
fdce97360872454fb3771ff31cb45df8|dw_e435ecd0709f.agg_dailypositionmonthly	fdcb2e9011044e58b7df4dde95de6852	fdcb2e9011044e58b7df4dde95de6852	639329281374815313	\N	2	0	0	2026-12-15 10:42:17.621837
114e68003f0f442e846fa2c3f40b07e6|dw_e435ecd0709f.fact_inspection	c06d1de52c114cdd8f81b6a501f93396	c06d1de52c114cdd8f81b6a501f93396	639329281378422161	\N	3	0	0	2026-12-15 10:42:18.056398
902912298b8c4d38b6554851d147afb9|dw_e435ecd0709f.agg_inspectionmonthly	04f834f9f8df4901a183de7b3ada8ee1	04f834f9f8df4901a183de7b3ada8ee1	639329281382180541	\N	2	0	0	2026-12-15 10:42:18.405221
\.


--
-- Data for Name: component; Type: TABLE DATA; Schema: inventory_e435ecd0709f; Owner: -
--

COPY inventory_e435ecd0709f.component (sku, description) FROM stdin;
 A	  Replacement plates for workshop  
A 	  Replacement pins for inspection  
\.


--
-- Data for Name: daily_position; Type: TABLE DATA; Schema: inventory_e435ecd0709f; Owner: -
--

COPY inventory_e435ecd0709f.daily_position (sku, as_of, quantity) FROM stdin;
 A	2025-12-30	12.00
A 	2025-12-30	4.00
 A	2025-12-31	10.00
A 	2025-12-31	7.00
\.


--
-- Data for Name: inspection; Type: TABLE DATA; Schema: inventory_e435ecd0709f; Owner: -
--

COPY inventory_e435ecd0709f.inspection (sku, inspected_on) FROM stdin;
 A	2025-12-30
 A	2025-12-31
A 	2025-12-31
\.


--
-- Name: Dim_Component Dim_Component_pkey; Type: CONSTRAINT; Schema: dw_e435ecd0709f; Owner: -
--

ALTER TABLE ONLY dw_e435ecd0709f."Dim_Component"
    ADD CONSTRAINT "Dim_Component_pkey" PRIMARY KEY ("Sku");


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dw_e435ecd0709f; Owner: -
--

ALTER TABLE ONLY dw_e435ecd0709f.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dw_e435ecd0709f; Owner: -
--

ALTER TABLE ONLY dw_e435ecd0709f.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- Name: component component_pkey; Type: CONSTRAINT; Schema: inventory_e435ecd0709f; Owner: -
--

ALTER TABLE ONLY inventory_e435ecd0709f.component
    ADD CONSTRAINT component_pkey PRIMARY KEY (sku);


--
-- Name: daily_position daily_position_pkey; Type: CONSTRAINT; Schema: inventory_e435ecd0709f; Owner: -
--

ALTER TABLE ONLY inventory_e435ecd0709f.daily_position
    ADD CONSTRAINT daily_position_pkey PRIMARY KEY (sku, as_of);


--
-- Name: inspection inspection_pkey; Type: CONSTRAINT; Schema: inventory_e435ecd0709f; Owner: -
--

ALTER TABLE ONLY inventory_e435ecd0709f.inspection
    ADD CONSTRAINT inspection_pkey PRIMARY KEY (sku, inspected_on);


--
-- Name: daily_position daily_position_sku_fkey; Type: FK CONSTRAINT; Schema: inventory_e435ecd0709f; Owner: -
--

ALTER TABLE ONLY inventory_e435ecd0709f.daily_position
    ADD CONSTRAINT daily_position_sku_fkey FOREIGN KEY (sku) REFERENCES inventory_e435ecd0709f.component(sku);


--
-- Name: inspection inspection_sku_fkey; Type: FK CONSTRAINT; Schema: inventory_e435ecd0709f; Owner: -
--

ALTER TABLE ONLY inventory_e435ecd0709f.inspection
    ADD CONSTRAINT inspection_sku_fkey FOREIGN KEY (sku) REFERENCES inventory_e435ecd0709f.component(sku);


--
-- PostgreSQL database dump complete
--

\unrestrict LbTFJ4PSPQbvoowqWhN9iPpBAJEmmKYGeJXGMEhj4Hdavb9q3lpdOmx0iB4WKPZ


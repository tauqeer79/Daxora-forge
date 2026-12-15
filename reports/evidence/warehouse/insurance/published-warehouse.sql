--
-- PostgreSQL database dump
--

\restrict I8cvFwxq3BsqocMQyOIUVyMaqeWCeNCxbg8T98HbItAQ4QIithH9rOOnCYshBWa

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
-- Name: dw_301e8164e017; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dw_301e8164e017;


--
-- Name: src_301e8164e017; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA src_301e8164e017;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_SettlementMonthly; Type: TABLE; Schema: dw_301e8164e017; Owner: -
--

CREATE TABLE dw_301e8164e017."Agg_SettlementMonthly" (
    "Policy_Ref" integer,
    "Month" date,
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Dim_Policy; Type: TABLE; Schema: dw_301e8164e017; Owner: -
--

CREATE TABLE dw_301e8164e017."Dim_Policy" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Fact_Settlement; Type: TABLE; Schema: dw_301e8164e017; Owner: -
--

CREATE TABLE dw_301e8164e017."Fact_Settlement" (
    "Event_Id" integer NOT NULL,
    "Amount" numeric(16,2),
    "Revision" integer,
    "Posted_On" timestamp without time zone,
    "Policy_Ref" integer
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dw_301e8164e017; Owner: -
--

CREATE TABLE dw_301e8164e017.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dw_301e8164e017; Owner: -
--

CREATE TABLE dw_301e8164e017.daxora_load_ledger (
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
-- Name: policy; Type: TABLE; Schema: src_301e8164e017; Owner: -
--

CREATE TABLE src_301e8164e017.policy (
    id integer NOT NULL,
    label text
);


--
-- Name: settlement; Type: TABLE; Schema: src_301e8164e017; Owner: -
--

CREATE TABLE src_301e8164e017.settlement (
    event_id integer NOT NULL,
    amount numeric(16,2),
    revision integer,
    posted_on date,
    policy_ref integer
);


--
-- Name: COLUMN settlement.amount; Type: COMMENT; Schema: src_301e8164e017; Owner: -
--

COMMENT ON COLUMN src_301e8164e017.settlement.amount IS 'Signed transaction amount';


--
-- Data for Name: Agg_SettlementMonthly; Type: TABLE DATA; Schema: dw_301e8164e017; Owner: -
--

COPY dw_301e8164e017."Agg_SettlementMonthly" ("Policy_Ref", "Month", "Sum_Amount", "Row_Count") FROM stdin;
102	2025-01-01	21.75	2
103	2025-01-01	15.75	2
104	2025-01-01	46.00	2
105	2025-01-01	6.00	2
101	2025-01-01	30.50	2
\N	2024-12-01	7.50	1
\.


--
-- Data for Name: Dim_Policy; Type: TABLE DATA; Schema: dw_301e8164e017; Owner: -
--

COPY dw_301e8164e017."Dim_Policy" ("Id", "Label") FROM stdin;
101	Area 1
102	Area 2
103	Area 3
104	Area 4
105	Area 5
\.


--
-- Data for Name: Fact_Settlement; Type: TABLE DATA; Schema: dw_301e8164e017; Owner: -
--

COPY dw_301e8164e017."Fact_Settlement" ("Event_Id", "Amount", "Revision", "Posted_On", "Policy_Ref") FROM stdin;
2	21.50	2	2025-01-03 00:00:00	102
3	3.75	3	2025-01-04 00:00:00	103
4	-4.00	4	2025-01-05 00:00:00	104
5	5.00	5	2025-01-06 00:00:00	105
6	10.25	6	2025-01-07 00:00:00	101
7	0.25	7	2025-01-08 00:00:00	102
8	12.00	8	2025-01-09 00:00:00	103
9	50.00	9	2025-01-10 00:00:00	104
10	1.00	10	2025-01-11 00:00:00	105
1	20.25	11	2025-01-02 00:00:00	101
11	7.50	12	2024-12-01 00:00:00	\N
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dw_301e8164e017; Owner: -
--

COPY dw_301e8164e017.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
6f6300355667496f99460fea8151c1d1|dw_301e8164e017.dim_policy	639329280078251257	fced63cdb5cc4526847c7295d8908fa0	2026-12-15 10:40:08.101655
8b200dfb258f4a3b8b1a97dd0bf9d697|dw_301e8164e017.fact_settlement	639329280086281209	215623e2ef30460ba6074e82a8b9cf6a	2026-12-15 10:40:08.760486
8bc47801b9a44c6cba06c846af4c9891|dw_301e8164e017.fact_settlement	639329280102587030	9b2a799a50124d71b7d054beec9ac9bf	2026-12-15 10:40:10.371898
624c837c114d412996ab7f1b3c88f084|dw_301e8164e017.agg_settlementmonthly	639329280105340263	c49779c52abe4acf955ad6898a6d636d	2026-12-15 10:40:10.664879
f0cf5e9c019f4820a17e97a2aa54b0f4|dw_301e8164e017.fact_settlement	639329280111509414	40de6379873a431aae454603e5a6db1b	2026-12-15 10:40:11.262138
e2f0ed35ecc744f38f13c888f4c9d69c|dw_301e8164e017.fact_settlement	639329280116728362	e29265993df64e5aa629e24a8bdb4b63	2026-12-15 10:40:11.822738
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dw_301e8164e017; Owner: -
--

COPY dw_301e8164e017.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
6f6300355667496f99460fea8151c1d1|dw_301e8164e017.dim_policy	fced63cdb5cc4526847c7295d8908fa0	fced63cdb5cc4526847c7295d8908fa0	639329280078251257	\N	5	0	0	2026-12-15 10:40:08.101655
8b200dfb258f4a3b8b1a97dd0bf9d697|dw_301e8164e017.fact_settlement	215623e2ef30460ba6074e82a8b9cf6a	215623e2ef30460ba6074e82a8b9cf6a	639329280086281209	\N	10	0	0	2026-12-15 10:40:08.760486
624c837c114d412996ab7f1b3c88f084|dw_301e8164e017.agg_settlementmonthly	a57a52a914c3461daa46e7f9e509bc57	a57a52a914c3461daa46e7f9e509bc57	639329280089710147	\N	5	0	0	2026-12-15 10:40:09.130142
8bc47801b9a44c6cba06c846af4c9891|dw_301e8164e017.fact_settlement	079bb392a55f4935a2e12ba92642c31d	079bb392a55f4935a2e12ba92642c31d	639329280096620657	10	0	10	0	2026-12-15 10:40:09.789119
8bc47801b9a44c6cba06c846af4c9891|dw_301e8164e017.fact_settlement	97378ac424d242b585d1e60299fc7038	97378ac424d242b585d1e60299fc7038	639329280099693517	12	1	1	0	2026-12-15 10:40:10.08891
8bc47801b9a44c6cba06c846af4c9891|dw_301e8164e017.fact_settlement	9b2a799a50124d71b7d054beec9ac9bf	9b2a799a50124d71b7d054beec9ac9bf	639329280102587030	12	0	0	0	2026-12-15 10:40:10.371898
624c837c114d412996ab7f1b3c88f084|dw_301e8164e017.agg_settlementmonthly	c49779c52abe4acf955ad6898a6d636d	c49779c52abe4acf955ad6898a6d636d	639329280105340263	\N	6	0	0	2026-12-15 10:40:10.664879
f0cf5e9c019f4820a17e97a2aa54b0f4|dw_301e8164e017.fact_settlement	40de6379873a431aae454603e5a6db1b	40de6379873a431aae454603e5a6db1b	639329280111509414	\N	12	0	0	2026-12-15 10:40:11.262138
e2f0ed35ecc744f38f13c888f4c9d69c|dw_301e8164e017.fact_settlement	e29265993df64e5aa629e24a8bdb4b63	e29265993df64e5aa629e24a8bdb4b63	639329280116728362	\N	11	0	0	2026-12-15 10:40:11.822738
\.


--
-- Data for Name: policy; Type: TABLE DATA; Schema: src_301e8164e017; Owner: -
--

COPY src_301e8164e017.policy (id, label) FROM stdin;
101	Area 1
102	Area 2
103	Area 3
104	Area 4
105	Area 5
9999	Late member
\.


--
-- Data for Name: settlement; Type: TABLE DATA; Schema: src_301e8164e017; Owner: -
--

COPY src_301e8164e017.settlement (event_id, amount, revision, posted_on, policy_ref) FROM stdin;
2	21.50	2	2025-01-03	102
3	3.75	3	2025-01-04	103
4	-4.00	4	2025-01-05	104
5	5.00	5	2025-01-06	105
6	10.25	6	2025-01-07	101
7	0.25	7	2025-01-08	102
8	12.00	8	2025-01-09	103
9	50.00	9	2025-01-10	104
10	1.00	10	2025-01-11	105
1	20.25	11	2025-01-02	101
11	7.50	12	2024-12-01	\N
99	8.00	100	2025-01-01	9999
\.


--
-- Name: Dim_Policy Dim_Policy_pkey; Type: CONSTRAINT; Schema: dw_301e8164e017; Owner: -
--

ALTER TABLE ONLY dw_301e8164e017."Dim_Policy"
    ADD CONSTRAINT "Dim_Policy_pkey" PRIMARY KEY ("Id");


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dw_301e8164e017; Owner: -
--

ALTER TABLE ONLY dw_301e8164e017.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dw_301e8164e017; Owner: -
--

ALTER TABLE ONLY dw_301e8164e017.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- Name: policy policy_pkey; Type: CONSTRAINT; Schema: src_301e8164e017; Owner: -
--

ALTER TABLE ONLY src_301e8164e017.policy
    ADD CONSTRAINT policy_pkey PRIMARY KEY (id);


--
-- Name: settlement settlement_pkey; Type: CONSTRAINT; Schema: src_301e8164e017; Owner: -
--

ALTER TABLE ONLY src_301e8164e017.settlement
    ADD CONSTRAINT settlement_pkey PRIMARY KEY (event_id);


--
-- PostgreSQL database dump complete
--

\unrestrict I8cvFwxq3BsqocMQyOIUVyMaqeWCeNCxbg8T98HbItAQ4QIithH9rOOnCYshBWa


--
-- PostgreSQL database dump
--

\restrict aoZbAfrJ5agh1hCVZWYm6ZqOCmHwFwHklEpz1skjl0a7ODiKgrsyas5PtHJlbmw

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
-- Name: dw_a5b3a89d2940; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dw_a5b3a89d2940;


--
-- Name: src_a5b3a89d2940; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA src_a5b3a89d2940;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Agg_MovementMonthly; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Agg_MovementMonthly" (
    "Attribute_10_Ref" integer,
    "Attribute_11_Ref" integer,
    "Attribute_12_Ref" integer,
    "Attribute_13_Ref" integer,
    "Attribute_14_Ref" integer,
    "Attribute_15_Ref" integer,
    "Attribute_16_Ref" integer,
    "Attribute_17_Ref" integer,
    "Attribute_18_Ref" integer,
    "Attribute_19_Ref" integer,
    "Attribute_1_Ref" integer,
    "Attribute_20_Ref" integer,
    "Attribute_21_Ref" integer,
    "Attribute_22_Ref" integer,
    "Attribute_23_Ref" integer,
    "Attribute_24_Ref" integer,
    "Attribute_25_Ref" integer,
    "Attribute_26_Ref" integer,
    "Attribute_27_Ref" integer,
    "Attribute_28_Ref" integer,
    "Attribute_29_Ref" integer,
    "Attribute_2_Ref" integer,
    "Attribute_30_Ref" integer,
    "Attribute_31_Ref" integer,
    "Attribute_32_Ref" integer,
    "Attribute_33_Ref" integer,
    "Attribute_34_Ref" integer,
    "Attribute_35_Ref" integer,
    "Attribute_36_Ref" integer,
    "Attribute_37_Ref" integer,
    "Attribute_38_Ref" integer,
    "Attribute_39_Ref" integer,
    "Attribute_3_Ref" integer,
    "Attribute_40_Ref" integer,
    "Attribute_41_Ref" integer,
    "Attribute_42_Ref" integer,
    "Attribute_43_Ref" integer,
    "Attribute_44_Ref" integer,
    "Attribute_45_Ref" integer,
    "Attribute_46_Ref" integer,
    "Attribute_47_Ref" integer,
    "Attribute_48_Ref" integer,
    "Attribute_49_Ref" integer,
    "Attribute_4_Ref" integer,
    "Attribute_5_Ref" integer,
    "Attribute_6_Ref" integer,
    "Attribute_7_Ref" integer,
    "Attribute_8_Ref" integer,
    "Attribute_9_Ref" integer,
    "Month" date,
    "Sum_Amount" numeric(38,2),
    "Row_Count" bigint NOT NULL
);


--
-- Name: Dim_Attribute1; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute1" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute10; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute10" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute11; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute11" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute12; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute12" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute13; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute13" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute14; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute14" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute15; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute15" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute16; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute16" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute17; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute17" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute18; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute18" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute19; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute19" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute2; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute2" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute20; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute20" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute21; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute21" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute22; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute22" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute23; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute23" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute24; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute24" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute25; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute25" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute26; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute26" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute27; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute27" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute28; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute28" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute29; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute29" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute3; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute3" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute30; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute30" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute31; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute31" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute32; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute32" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute33; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute33" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute34; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute34" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute35; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute35" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute36; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute36" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute37; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute37" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute38; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute38" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute39; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute39" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute4; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute4" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute40; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute40" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute41; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute41" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute42; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute42" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute43; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute43" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute44; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute44" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute45; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute45" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute46; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute46" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute47; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute47" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute48; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute48" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute49; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute49" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute5; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute5" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute6; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute6" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute7; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute7" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute8; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute8" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Dim_Attribute9; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Dim_Attribute9" (
    "Id" integer NOT NULL,
    "Label" text
);


--
-- Name: Fact_Movement; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940."Fact_Movement" (
    "Event_Id" integer NOT NULL,
    "Amount" numeric(16,2),
    "Revision" integer,
    "Posted_On" timestamp without time zone,
    "Attribute_1_Ref" integer,
    "Attribute_2_Ref" integer,
    "Attribute_3_Ref" integer,
    "Attribute_4_Ref" integer,
    "Attribute_5_Ref" integer,
    "Attribute_6_Ref" integer,
    "Attribute_7_Ref" integer,
    "Attribute_8_Ref" integer,
    "Attribute_9_Ref" integer,
    "Attribute_10_Ref" integer,
    "Attribute_11_Ref" integer,
    "Attribute_12_Ref" integer,
    "Attribute_13_Ref" integer,
    "Attribute_14_Ref" integer,
    "Attribute_15_Ref" integer,
    "Attribute_16_Ref" integer,
    "Attribute_17_Ref" integer,
    "Attribute_18_Ref" integer,
    "Attribute_19_Ref" integer,
    "Attribute_20_Ref" integer,
    "Attribute_21_Ref" integer,
    "Attribute_22_Ref" integer,
    "Attribute_23_Ref" integer,
    "Attribute_24_Ref" integer,
    "Attribute_25_Ref" integer,
    "Attribute_26_Ref" integer,
    "Attribute_27_Ref" integer,
    "Attribute_28_Ref" integer,
    "Attribute_29_Ref" integer,
    "Attribute_30_Ref" integer,
    "Attribute_31_Ref" integer,
    "Attribute_32_Ref" integer,
    "Attribute_33_Ref" integer,
    "Attribute_34_Ref" integer,
    "Attribute_35_Ref" integer,
    "Attribute_36_Ref" integer,
    "Attribute_37_Ref" integer,
    "Attribute_38_Ref" integer,
    "Attribute_39_Ref" integer,
    "Attribute_40_Ref" integer,
    "Attribute_41_Ref" integer,
    "Attribute_42_Ref" integer,
    "Attribute_43_Ref" integer,
    "Attribute_44_Ref" integer,
    "Attribute_45_Ref" integer,
    "Attribute_46_Ref" integer,
    "Attribute_47_Ref" integer,
    "Attribute_48_Ref" integer,
    "Attribute_49_Ref" integer
);


--
-- Name: daxora_load_fence; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940.daxora_load_fence (
    fence_key text NOT NULL,
    epoch bigint NOT NULL,
    attempt_id text NOT NULL,
    updated_at timestamp without time zone NOT NULL
);


--
-- Name: daxora_load_ledger; Type: TABLE; Schema: dw_a5b3a89d2940; Owner: -
--

CREATE TABLE dw_a5b3a89d2940.daxora_load_ledger (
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
-- Name: attribute_1; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_1 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_10; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_10 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_11; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_11 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_12; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_12 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_13; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_13 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_14; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_14 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_15; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_15 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_16; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_16 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_17; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_17 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_18; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_18 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_19; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_19 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_2; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_2 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_20; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_20 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_21; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_21 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_22; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_22 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_23; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_23 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_24; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_24 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_25; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_25 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_26; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_26 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_27; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_27 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_28; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_28 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_29; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_29 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_3; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_3 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_30; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_30 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_31; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_31 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_32; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_32 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_33; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_33 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_34; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_34 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_35; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_35 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_36; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_36 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_37; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_37 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_38; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_38 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_39; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_39 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_4; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_4 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_40; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_40 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_41; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_41 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_42; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_42 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_43; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_43 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_44; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_44 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_45; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_45 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_46; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_46 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_47; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_47 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_48; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_48 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_49; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_49 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_5; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_5 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_6; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_6 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_7; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_7 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_8; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_8 (
    id integer NOT NULL,
    label text
);


--
-- Name: attribute_9; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.attribute_9 (
    id integer NOT NULL,
    label text
);


--
-- Name: movement; Type: TABLE; Schema: src_a5b3a89d2940; Owner: -
--

CREATE TABLE src_a5b3a89d2940.movement (
    event_id integer NOT NULL,
    amount numeric(16,2),
    revision integer,
    posted_on date,
    attribute_1_ref integer,
    attribute_2_ref integer,
    attribute_3_ref integer,
    attribute_4_ref integer,
    attribute_5_ref integer,
    attribute_6_ref integer,
    attribute_7_ref integer,
    attribute_8_ref integer,
    attribute_9_ref integer,
    attribute_10_ref integer,
    attribute_11_ref integer,
    attribute_12_ref integer,
    attribute_13_ref integer,
    attribute_14_ref integer,
    attribute_15_ref integer,
    attribute_16_ref integer,
    attribute_17_ref integer,
    attribute_18_ref integer,
    attribute_19_ref integer,
    attribute_20_ref integer,
    attribute_21_ref integer,
    attribute_22_ref integer,
    attribute_23_ref integer,
    attribute_24_ref integer,
    attribute_25_ref integer,
    attribute_26_ref integer,
    attribute_27_ref integer,
    attribute_28_ref integer,
    attribute_29_ref integer,
    attribute_30_ref integer,
    attribute_31_ref integer,
    attribute_32_ref integer,
    attribute_33_ref integer,
    attribute_34_ref integer,
    attribute_35_ref integer,
    attribute_36_ref integer,
    attribute_37_ref integer,
    attribute_38_ref integer,
    attribute_39_ref integer,
    attribute_40_ref integer,
    attribute_41_ref integer,
    attribute_42_ref integer,
    attribute_43_ref integer,
    attribute_44_ref integer,
    attribute_45_ref integer,
    attribute_46_ref integer,
    attribute_47_ref integer,
    attribute_48_ref integer,
    attribute_49_ref integer
);


--
-- Name: COLUMN movement.amount; Type: COMMENT; Schema: src_a5b3a89d2940; Owner: -
--

COMMENT ON COLUMN src_a5b3a89d2940.movement.amount IS 'Signed transaction amount';


--
-- Data for Name: Agg_MovementMonthly; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Agg_MovementMonthly" ("Attribute_10_Ref", "Attribute_11_Ref", "Attribute_12_Ref", "Attribute_13_Ref", "Attribute_14_Ref", "Attribute_15_Ref", "Attribute_16_Ref", "Attribute_17_Ref", "Attribute_18_Ref", "Attribute_19_Ref", "Attribute_1_Ref", "Attribute_20_Ref", "Attribute_21_Ref", "Attribute_22_Ref", "Attribute_23_Ref", "Attribute_24_Ref", "Attribute_25_Ref", "Attribute_26_Ref", "Attribute_27_Ref", "Attribute_28_Ref", "Attribute_29_Ref", "Attribute_2_Ref", "Attribute_30_Ref", "Attribute_31_Ref", "Attribute_32_Ref", "Attribute_33_Ref", "Attribute_34_Ref", "Attribute_35_Ref", "Attribute_36_Ref", "Attribute_37_Ref", "Attribute_38_Ref", "Attribute_39_Ref", "Attribute_3_Ref", "Attribute_40_Ref", "Attribute_41_Ref", "Attribute_42_Ref", "Attribute_43_Ref", "Attribute_44_Ref", "Attribute_45_Ref", "Attribute_46_Ref", "Attribute_47_Ref", "Attribute_48_Ref", "Attribute_49_Ref", "Attribute_4_Ref", "Attribute_5_Ref", "Attribute_6_Ref", "Attribute_7_Ref", "Attribute_8_Ref", "Attribute_9_Ref", "Month", "Sum_Amount", "Row_Count") FROM stdin;
1002	1102	1202	1302	1402	1502	1602	1702	1802	1902	102	2002	2102	2202	2302	2402	2502	2602	2702	2802	2902	202	3002	3102	3202	3302	3402	3502	3602	3702	3802	3902	302	4002	4102	4202	4302	4402	4502	4602	4702	4802	4902	402	502	602	702	802	902	2025-01-01	21.75	2
1003	1103	1203	1303	1403	1503	1603	1703	1803	1903	103	2003	2103	2203	2303	2403	2503	2603	2703	2803	2903	203	3003	3103	3203	3303	3403	3503	3603	3703	3803	3903	303	4003	4103	4203	4303	4403	4503	4603	4703	4803	4903	403	503	603	703	803	903	2025-01-01	15.75	2
1004	1104	1204	1304	1404	1504	1604	1704	1804	1904	104	2004	2104	2204	2304	2404	2504	2604	2704	2804	2904	204	3004	3104	3204	3304	3404	3504	3604	3704	3804	3904	304	4004	4104	4204	4304	4404	4504	4604	4704	4804	4904	404	504	604	704	804	904	2025-01-01	46.00	2
1005	1105	1205	1305	1405	1505	1605	1705	1805	1905	105	2005	2105	2205	2305	2405	2505	2605	2705	2805	2905	205	3005	3105	3205	3305	3405	3505	3605	3705	3805	3905	305	4005	4105	4205	4305	4405	4505	4605	4705	4805	4905	405	505	605	705	805	905	2025-01-01	6.00	2
1001	1101	1201	1301	1401	1501	1601	1701	1801	1901	101	2001	2101	2201	2301	2401	2501	2601	2701	2801	2901	201	3001	3101	3201	3301	3401	3501	3601	3701	3801	3901	301	4001	4101	4201	4301	4401	4501	4601	4701	4801	4901	401	501	601	701	801	901	2025-01-01	30.50	2
\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	2024-12-01	7.50	1
\.


--
-- Data for Name: Dim_Attribute1; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute1" ("Id", "Label") FROM stdin;
101	Area 1
102	Area 2
103	Area 3
104	Area 4
105	Area 5
\.


--
-- Data for Name: Dim_Attribute10; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute10" ("Id", "Label") FROM stdin;
1001	Area 1
1002	Area 2
1003	Area 3
1004	Area 4
1005	Area 5
\.


--
-- Data for Name: Dim_Attribute11; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute11" ("Id", "Label") FROM stdin;
1101	Area 1
1102	Area 2
1103	Area 3
1104	Area 4
1105	Area 5
\.


--
-- Data for Name: Dim_Attribute12; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute12" ("Id", "Label") FROM stdin;
1201	Area 1
1202	Area 2
1203	Area 3
1204	Area 4
1205	Area 5
\.


--
-- Data for Name: Dim_Attribute13; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute13" ("Id", "Label") FROM stdin;
1301	Area 1
1302	Area 2
1303	Area 3
1304	Area 4
1305	Area 5
\.


--
-- Data for Name: Dim_Attribute14; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute14" ("Id", "Label") FROM stdin;
1401	Area 1
1402	Area 2
1403	Area 3
1404	Area 4
1405	Area 5
\.


--
-- Data for Name: Dim_Attribute15; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute15" ("Id", "Label") FROM stdin;
1501	Area 1
1502	Area 2
1503	Area 3
1504	Area 4
1505	Area 5
\.


--
-- Data for Name: Dim_Attribute16; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute16" ("Id", "Label") FROM stdin;
1601	Area 1
1602	Area 2
1603	Area 3
1604	Area 4
1605	Area 5
\.


--
-- Data for Name: Dim_Attribute17; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute17" ("Id", "Label") FROM stdin;
1701	Area 1
1702	Area 2
1703	Area 3
1704	Area 4
1705	Area 5
\.


--
-- Data for Name: Dim_Attribute18; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute18" ("Id", "Label") FROM stdin;
1801	Area 1
1802	Area 2
1803	Area 3
1804	Area 4
1805	Area 5
\.


--
-- Data for Name: Dim_Attribute19; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute19" ("Id", "Label") FROM stdin;
1901	Area 1
1902	Area 2
1903	Area 3
1904	Area 4
1905	Area 5
\.


--
-- Data for Name: Dim_Attribute2; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute2" ("Id", "Label") FROM stdin;
201	Area 1
202	Area 2
203	Area 3
204	Area 4
205	Area 5
\.


--
-- Data for Name: Dim_Attribute20; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute20" ("Id", "Label") FROM stdin;
2001	Area 1
2002	Area 2
2003	Area 3
2004	Area 4
2005	Area 5
\.


--
-- Data for Name: Dim_Attribute21; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute21" ("Id", "Label") FROM stdin;
2101	Area 1
2102	Area 2
2103	Area 3
2104	Area 4
2105	Area 5
\.


--
-- Data for Name: Dim_Attribute22; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute22" ("Id", "Label") FROM stdin;
2201	Area 1
2202	Area 2
2203	Area 3
2204	Area 4
2205	Area 5
\.


--
-- Data for Name: Dim_Attribute23; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute23" ("Id", "Label") FROM stdin;
2301	Area 1
2302	Area 2
2303	Area 3
2304	Area 4
2305	Area 5
\.


--
-- Data for Name: Dim_Attribute24; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute24" ("Id", "Label") FROM stdin;
2401	Area 1
2402	Area 2
2403	Area 3
2404	Area 4
2405	Area 5
\.


--
-- Data for Name: Dim_Attribute25; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute25" ("Id", "Label") FROM stdin;
2501	Area 1
2502	Area 2
2503	Area 3
2504	Area 4
2505	Area 5
\.


--
-- Data for Name: Dim_Attribute26; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute26" ("Id", "Label") FROM stdin;
2601	Area 1
2602	Area 2
2603	Area 3
2604	Area 4
2605	Area 5
\.


--
-- Data for Name: Dim_Attribute27; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute27" ("Id", "Label") FROM stdin;
2701	Area 1
2702	Area 2
2703	Area 3
2704	Area 4
2705	Area 5
\.


--
-- Data for Name: Dim_Attribute28; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute28" ("Id", "Label") FROM stdin;
2801	Area 1
2802	Area 2
2803	Area 3
2804	Area 4
2805	Area 5
\.


--
-- Data for Name: Dim_Attribute29; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute29" ("Id", "Label") FROM stdin;
2901	Area 1
2902	Area 2
2903	Area 3
2904	Area 4
2905	Area 5
\.


--
-- Data for Name: Dim_Attribute3; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute3" ("Id", "Label") FROM stdin;
301	Area 1
302	Area 2
303	Area 3
304	Area 4
305	Area 5
\.


--
-- Data for Name: Dim_Attribute30; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute30" ("Id", "Label") FROM stdin;
3001	Area 1
3002	Area 2
3003	Area 3
3004	Area 4
3005	Area 5
\.


--
-- Data for Name: Dim_Attribute31; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute31" ("Id", "Label") FROM stdin;
3101	Area 1
3102	Area 2
3103	Area 3
3104	Area 4
3105	Area 5
\.


--
-- Data for Name: Dim_Attribute32; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute32" ("Id", "Label") FROM stdin;
3201	Area 1
3202	Area 2
3203	Area 3
3204	Area 4
3205	Area 5
\.


--
-- Data for Name: Dim_Attribute33; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute33" ("Id", "Label") FROM stdin;
3301	Area 1
3302	Area 2
3303	Area 3
3304	Area 4
3305	Area 5
\.


--
-- Data for Name: Dim_Attribute34; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute34" ("Id", "Label") FROM stdin;
3401	Area 1
3402	Area 2
3403	Area 3
3404	Area 4
3405	Area 5
\.


--
-- Data for Name: Dim_Attribute35; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute35" ("Id", "Label") FROM stdin;
3501	Area 1
3502	Area 2
3503	Area 3
3504	Area 4
3505	Area 5
\.


--
-- Data for Name: Dim_Attribute36; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute36" ("Id", "Label") FROM stdin;
3601	Area 1
3602	Area 2
3603	Area 3
3604	Area 4
3605	Area 5
\.


--
-- Data for Name: Dim_Attribute37; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute37" ("Id", "Label") FROM stdin;
3701	Area 1
3702	Area 2
3703	Area 3
3704	Area 4
3705	Area 5
\.


--
-- Data for Name: Dim_Attribute38; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute38" ("Id", "Label") FROM stdin;
3801	Area 1
3802	Area 2
3803	Area 3
3804	Area 4
3805	Area 5
\.


--
-- Data for Name: Dim_Attribute39; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute39" ("Id", "Label") FROM stdin;
3901	Area 1
3902	Area 2
3903	Area 3
3904	Area 4
3905	Area 5
\.


--
-- Data for Name: Dim_Attribute4; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute4" ("Id", "Label") FROM stdin;
401	Area 1
402	Area 2
403	Area 3
404	Area 4
405	Area 5
\.


--
-- Data for Name: Dim_Attribute40; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute40" ("Id", "Label") FROM stdin;
4001	Area 1
4002	Area 2
4003	Area 3
4004	Area 4
4005	Area 5
\.


--
-- Data for Name: Dim_Attribute41; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute41" ("Id", "Label") FROM stdin;
4101	Area 1
4102	Area 2
4103	Area 3
4104	Area 4
4105	Area 5
\.


--
-- Data for Name: Dim_Attribute42; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute42" ("Id", "Label") FROM stdin;
4201	Area 1
4202	Area 2
4203	Area 3
4204	Area 4
4205	Area 5
\.


--
-- Data for Name: Dim_Attribute43; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute43" ("Id", "Label") FROM stdin;
4301	Area 1
4302	Area 2
4303	Area 3
4304	Area 4
4305	Area 5
\.


--
-- Data for Name: Dim_Attribute44; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute44" ("Id", "Label") FROM stdin;
4401	Area 1
4402	Area 2
4403	Area 3
4404	Area 4
4405	Area 5
\.


--
-- Data for Name: Dim_Attribute45; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute45" ("Id", "Label") FROM stdin;
4501	Area 1
4502	Area 2
4503	Area 3
4504	Area 4
4505	Area 5
\.


--
-- Data for Name: Dim_Attribute46; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute46" ("Id", "Label") FROM stdin;
4601	Area 1
4602	Area 2
4603	Area 3
4604	Area 4
4605	Area 5
\.


--
-- Data for Name: Dim_Attribute47; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute47" ("Id", "Label") FROM stdin;
4701	Area 1
4702	Area 2
4703	Area 3
4704	Area 4
4705	Area 5
\.


--
-- Data for Name: Dim_Attribute48; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute48" ("Id", "Label") FROM stdin;
4801	Area 1
4802	Area 2
4803	Area 3
4804	Area 4
4805	Area 5
\.


--
-- Data for Name: Dim_Attribute49; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute49" ("Id", "Label") FROM stdin;
4901	Area 1
4902	Area 2
4903	Area 3
4904	Area 4
4905	Area 5
\.


--
-- Data for Name: Dim_Attribute5; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute5" ("Id", "Label") FROM stdin;
501	Area 1
502	Area 2
503	Area 3
504	Area 4
505	Area 5
\.


--
-- Data for Name: Dim_Attribute6; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute6" ("Id", "Label") FROM stdin;
601	Area 1
602	Area 2
603	Area 3
604	Area 4
605	Area 5
\.


--
-- Data for Name: Dim_Attribute7; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute7" ("Id", "Label") FROM stdin;
701	Area 1
702	Area 2
703	Area 3
704	Area 4
705	Area 5
\.


--
-- Data for Name: Dim_Attribute8; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute8" ("Id", "Label") FROM stdin;
801	Area 1
802	Area 2
803	Area 3
804	Area 4
805	Area 5
\.


--
-- Data for Name: Dim_Attribute9; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Dim_Attribute9" ("Id", "Label") FROM stdin;
901	Area 1
902	Area 2
903	Area 3
904	Area 4
905	Area 5
\.


--
-- Data for Name: Fact_Movement; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940."Fact_Movement" ("Event_Id", "Amount", "Revision", "Posted_On", "Attribute_1_Ref", "Attribute_2_Ref", "Attribute_3_Ref", "Attribute_4_Ref", "Attribute_5_Ref", "Attribute_6_Ref", "Attribute_7_Ref", "Attribute_8_Ref", "Attribute_9_Ref", "Attribute_10_Ref", "Attribute_11_Ref", "Attribute_12_Ref", "Attribute_13_Ref", "Attribute_14_Ref", "Attribute_15_Ref", "Attribute_16_Ref", "Attribute_17_Ref", "Attribute_18_Ref", "Attribute_19_Ref", "Attribute_20_Ref", "Attribute_21_Ref", "Attribute_22_Ref", "Attribute_23_Ref", "Attribute_24_Ref", "Attribute_25_Ref", "Attribute_26_Ref", "Attribute_27_Ref", "Attribute_28_Ref", "Attribute_29_Ref", "Attribute_30_Ref", "Attribute_31_Ref", "Attribute_32_Ref", "Attribute_33_Ref", "Attribute_34_Ref", "Attribute_35_Ref", "Attribute_36_Ref", "Attribute_37_Ref", "Attribute_38_Ref", "Attribute_39_Ref", "Attribute_40_Ref", "Attribute_41_Ref", "Attribute_42_Ref", "Attribute_43_Ref", "Attribute_44_Ref", "Attribute_45_Ref", "Attribute_46_Ref", "Attribute_47_Ref", "Attribute_48_Ref", "Attribute_49_Ref") FROM stdin;
2	21.50	2	2025-01-03 00:00:00	102	202	302	402	502	602	702	802	902	1002	1102	1202	1302	1402	1502	1602	1702	1802	1902	2002	2102	2202	2302	2402	2502	2602	2702	2802	2902	3002	3102	3202	3302	3402	3502	3602	3702	3802	3902	4002	4102	4202	4302	4402	4502	4602	4702	4802	4902
3	3.75	3	2025-01-04 00:00:00	103	203	303	403	503	603	703	803	903	1003	1103	1203	1303	1403	1503	1603	1703	1803	1903	2003	2103	2203	2303	2403	2503	2603	2703	2803	2903	3003	3103	3203	3303	3403	3503	3603	3703	3803	3903	4003	4103	4203	4303	4403	4503	4603	4703	4803	4903
4	-4.00	4	2025-01-05 00:00:00	104	204	304	404	504	604	704	804	904	1004	1104	1204	1304	1404	1504	1604	1704	1804	1904	2004	2104	2204	2304	2404	2504	2604	2704	2804	2904	3004	3104	3204	3304	3404	3504	3604	3704	3804	3904	4004	4104	4204	4304	4404	4504	4604	4704	4804	4904
5	5.00	5	2025-01-06 00:00:00	105	205	305	405	505	605	705	805	905	1005	1105	1205	1305	1405	1505	1605	1705	1805	1905	2005	2105	2205	2305	2405	2505	2605	2705	2805	2905	3005	3105	3205	3305	3405	3505	3605	3705	3805	3905	4005	4105	4205	4305	4405	4505	4605	4705	4805	4905
6	10.25	6	2025-01-07 00:00:00	101	201	301	401	501	601	701	801	901	1001	1101	1201	1301	1401	1501	1601	1701	1801	1901	2001	2101	2201	2301	2401	2501	2601	2701	2801	2901	3001	3101	3201	3301	3401	3501	3601	3701	3801	3901	4001	4101	4201	4301	4401	4501	4601	4701	4801	4901
7	0.25	7	2025-01-08 00:00:00	102	202	302	402	502	602	702	802	902	1002	1102	1202	1302	1402	1502	1602	1702	1802	1902	2002	2102	2202	2302	2402	2502	2602	2702	2802	2902	3002	3102	3202	3302	3402	3502	3602	3702	3802	3902	4002	4102	4202	4302	4402	4502	4602	4702	4802	4902
8	12.00	8	2025-01-09 00:00:00	103	203	303	403	503	603	703	803	903	1003	1103	1203	1303	1403	1503	1603	1703	1803	1903	2003	2103	2203	2303	2403	2503	2603	2703	2803	2903	3003	3103	3203	3303	3403	3503	3603	3703	3803	3903	4003	4103	4203	4303	4403	4503	4603	4703	4803	4903
9	50.00	9	2025-01-10 00:00:00	104	204	304	404	504	604	704	804	904	1004	1104	1204	1304	1404	1504	1604	1704	1804	1904	2004	2104	2204	2304	2404	2504	2604	2704	2804	2904	3004	3104	3204	3304	3404	3504	3604	3704	3804	3904	4004	4104	4204	4304	4404	4504	4604	4704	4804	4904
10	1.00	10	2025-01-11 00:00:00	105	205	305	405	505	605	705	805	905	1005	1105	1205	1305	1405	1505	1605	1705	1805	1905	2005	2105	2205	2305	2405	2505	2605	2705	2805	2905	3005	3105	3205	3305	3405	3505	3605	3705	3805	3905	4005	4105	4205	4305	4405	4505	4605	4705	4805	4905
1	20.25	11	2025-01-02 00:00:00	101	201	301	401	501	601	701	801	901	1001	1101	1201	1301	1401	1501	1601	1701	1801	1901	2001	2101	2201	2301	2401	2501	2601	2701	2801	2901	3001	3101	3201	3301	3401	3501	3601	3701	3801	3901	4001	4101	4201	4301	4401	4501	4601	4701	4801	4901
11	7.50	12	2024-12-01 00:00:00	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N
\.


--
-- Data for Name: daxora_load_fence; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940.daxora_load_fence (fence_key, epoch, attempt_id, updated_at) FROM stdin;
013063f5c47e43cdb14e38345f577e45|dw_a5b3a89d2940.dim_attribute1	639329280671458607	1dc5cb5823574b4da6ab258e8ef01006	2026-12-15 10:41:07.431839
5b09262d830548ecbf512f4a693ce839|dw_a5b3a89d2940.dim_attribute2	639329280679194302	235cd8e8293a4492b7418605436473b5	2026-12-15 10:41:07.938458
d1879a8708d14ecbbfc6d9aebf5f7b5a|dw_a5b3a89d2940.dim_attribute3	639329280680961079	2b30b89694ba4a2fb71ce89e505c3264	2026-12-15 10:41:08.112139
753cfebc4cb14574a21cee9a9ff449c3|dw_a5b3a89d2940.dim_attribute4	639329280682620507	d5cd29763964424a9b03c5589ca6a24d	2026-12-15 10:41:08.282049
06ebe4b4798649b98cc7f44c05dd28d4|dw_a5b3a89d2940.dim_attribute5	639329280684747641	c83dc927233f4a289401ad7c212e4cc0	2026-12-15 10:41:08.488723
1240c63c2ff04ba9a29f1dd61182d069|dw_a5b3a89d2940.dim_attribute6	639329280686504635	a933f29fab494aaba2691d665d011feb	2026-12-15 10:41:08.687324
e21e10297ea94a15ab2978268d726d1c|dw_a5b3a89d2940.dim_attribute7	639329280688501023	3aac908bd69146e2b35673ce7834a362	2026-12-15 10:41:08.868358
26884b2024404d908929a59ad956723f|dw_a5b3a89d2940.dim_attribute8	639329280690317119	09e843f5da3e4f11879599355ae80098	2026-12-15 10:41:09.054003
d59bdc59d29c4bc3bf9b79b9c3bd7e34|dw_a5b3a89d2940.dim_attribute9	639329280691909674	7c2e2382d8144027a0b9363869a20590	2026-12-15 10:41:09.207269
db6e98fee6b3443f8d031a21b0b34dfa|dw_a5b3a89d2940.dim_attribute10	639329280693432692	2f7916afcbe44168a7fb7fe7bff9259b	2026-12-15 10:41:09.36021
b2f510ee341b4d9b9484c50b5310f2c8|dw_a5b3a89d2940.dim_attribute11	639329280694929943	426bd72b1d52472f8719e3a029892329	2026-12-15 10:41:09.530938
31dc437e82604ad5b153d1b90a7198d0|dw_a5b3a89d2940.dim_attribute12	639329280696895552	ccf4820f34f14011944a3d12a311945b	2026-12-15 10:41:09.707098
4d08c0aca15c40269d5ef7dfdb79f1eb|dw_a5b3a89d2940.dim_attribute13	639329280698461542	ec7093822ad046a2adb902ac27b3f6cb	2026-12-15 10:41:09.863175
e1b5adbec196454098c2c8e79635dce7|dw_a5b3a89d2940.dim_attribute14	639329280700063302	63c1b384147443f0878934d02c5a149c	2026-12-15 10:41:10.022392
e85b919de21047aea355bfaf1e38592a|dw_a5b3a89d2940.dim_attribute15	639329280701611870	dd788fd7e3474c07a12f6e355ef871b9	2026-12-15 10:41:10.178574
48885f20cf1449c1b02d997abbd2ed33|dw_a5b3a89d2940.dim_attribute16	639329280703328182	8c0cc832b8eb4566a92b681344ec2e8c	2026-12-15 10:41:10.355524
6a67ac38e71540059d765d9baf905384|dw_a5b3a89d2940.dim_attribute17	639329280705232414	09c790d5b0734c569803ea2c5e2e5715	2026-12-15 10:41:10.548356
fb34e7b1747d46bfa7ed7fdcc058d8b1|dw_a5b3a89d2940.dim_attribute18	639329280706978251	ee79d25d2e5d488d834f9e1d819e4369	2026-12-15 10:41:10.719669
7e2bb9519d114dfc9b62a4623f98abfd|dw_a5b3a89d2940.dim_attribute19	639329280709055541	cc41a7ca6c6e48a1a625ab62cf0c33bd	2026-12-15 10:41:10.938693
818ad34f050049f29205de8851d7a3c4|dw_a5b3a89d2940.dim_attribute20	639329280711209459	483c232394424272b512a890a3850842	2026-12-15 10:41:11.148948
14c32ce6c672448aa4af1b2a25d216d5|dw_a5b3a89d2940.dim_attribute21	639329280713220748	6190871f314445b4ad9716d520942e37	2026-12-15 10:41:11.34032
353b920c7fd64d29bca576aa4a558d11|dw_a5b3a89d2940.dim_attribute22	639329280715074188	f055e7d66d5540508e7ecf76836db239	2026-12-15 10:41:11.533738
772dc02ebf4744aebda1c3f535f8d27a|dw_a5b3a89d2940.dim_attribute23	639329280717301680	f70e7826f9d84677a9dc87aaecc9e7dd	2026-12-15 10:41:11.744794
4722c195cb594741a4f7ba590d16081c|dw_a5b3a89d2940.dim_attribute24	639329280718678836	353c51b9baa34dd49658867ac4217d53	2026-12-15 10:41:11.884702
fb39874cbf9b489eab2fbcef29097fed|dw_a5b3a89d2940.dim_attribute25	639329280720410938	bc123fcc3275484d81c244677e13e5fc	2026-12-15 10:41:12.055804
9fc978c874e446e2be3d62b7e91a89e7|dw_a5b3a89d2940.dim_attribute26	639329280721894791	37f68b21fd5d4dbb9769d17c49bd1f62	2026-12-15 10:41:12.21843
b66011f4fb194c99ab53526f7f1bdecb|dw_a5b3a89d2940.dim_attribute27	639329280723459923	61f62f79fac743f7baf20e3c93e6a9f8	2026-12-15 10:41:12.363776
ade8fa4bccbe419badf9b573552b5bc3|dw_a5b3a89d2940.dim_attribute28	639329280724963146	2244f48c7db749a2b8c4097419e21f41	2026-12-15 10:41:12.51058
17a103453c5b4dec82239cb1def16dd8|dw_a5b3a89d2940.dim_attribute29	639329280726260193	ece0cc591dd34b6e8c63f6736f042ada	2026-12-15 10:41:12.640243
71951e10159f4ae78a746f30134a3c75|dw_a5b3a89d2940.dim_attribute30	639329280727620261	8819c4504ab741689e5a0b9b1e3b4a82	2026-12-15 10:41:12.778466
44acb0fd3b3548b09bdb52ccd5d61ae2|dw_a5b3a89d2940.dim_attribute31	639329280729391238	5b53fb1db73c411899dd19239b784a76	2026-12-15 10:41:12.954497
b6604955fb144733a19be3b5030b0ed2|dw_a5b3a89d2940.dim_attribute32	639329280730664153	0977d459ae944a719ceab87cb69811ae	2026-12-15 10:41:13.082336
cf13ff82ec924e06b8a74dd72c7c54a1|dw_a5b3a89d2940.dim_attribute33	639329280732129428	786f7aef5909489caf7f5504a5e8d0c5	2026-12-15 10:41:13.227957
6aeceadc1f244a40904e5285ebff7237|dw_a5b3a89d2940.dim_attribute34	639329280733568808	aba8b7df415447c79455a16d0fd9ee75	2026-12-15 10:41:13.373649
89d8de92eae249959ec8357bbc55040b|dw_a5b3a89d2940.dim_attribute35	639329280735041742	0e798bbaaaca47af9168d9819f8aac4e	2026-12-15 10:41:13.53107
81ef57b81d8a41c0bc96d65201660f5a|dw_a5b3a89d2940.dim_attribute36	639329280736859253	c1ef164b898147078e7393dbe05ff1ea	2026-12-15 10:41:13.71672
26d9964c965f4f3793b1621eca32dac1|dw_a5b3a89d2940.dim_attribute37	639329280738902628	d438558c53d14718950f97d2a5a0cddc	2026-12-15 10:41:13.911995
0bc596815edd4bbe8d2058b27cb8c766|dw_a5b3a89d2940.dim_attribute38	639329280741292898	9940185b3f0c4614a34d742cfd7e7dc4	2026-12-15 10:41:14.154685
3fd9bb24af664089830af915a3b6b5b9|dw_a5b3a89d2940.dim_attribute39	639329280743557532	5bf4be2e0b254dfaa19f3431fb0a5200	2026-12-15 10:41:14.388252
7fed69ded6344677a7333304f2a2e6a2|dw_a5b3a89d2940.dim_attribute40	639329280745573765	b56344a2c31b4d47ac82ce0227a0bca7	2026-12-15 10:41:14.59903
c91f108a8d1340808245783d4f987898|dw_a5b3a89d2940.dim_attribute41	639329280747925446	b83d29d2e12540eeb3c10cda13dc06e7	2026-12-15 10:41:14.832264
d5ffcacbeba14648aa8417e11a5183d5|dw_a5b3a89d2940.dim_attribute42	639329280749947456	39ae51eac22a4694825974da93712499	2026-12-15 10:41:15.010221
b5a487f027cc458bb1a2951ef4b36887|dw_a5b3a89d2940.dim_attribute43	639329280751644320	29f8a14d90ce4fdea50238a096ada594	2026-12-15 10:41:15.184757
50c93204fda24e6bb7fb1a1644ac9c87|dw_a5b3a89d2940.dim_attribute44	639329280753666429	4cc292057497405f8c7dbe912f7bedb9	2026-12-15 10:41:15.39613
be2f623742914204aa054ea7f82fd24f|dw_a5b3a89d2940.dim_attribute45	639329280755856982	9beaa64dbb4f4ad7a053043e52d90a8d	2026-12-15 10:41:15.611052
05509e49d1404544a02e3219ffdf15de|dw_a5b3a89d2940.dim_attribute46	639329280758004148	80fd27d24996453a9cbc284ecde0ce2f	2026-12-15 10:41:15.836082
e97ddc90efe6474fa3983917271e219a|dw_a5b3a89d2940.dim_attribute47	639329280760308826	c94e5713ad7b49298b868e96deb32508	2026-12-15 10:41:16.081964
8994d04a2cb046879fb59469a45eba28|dw_a5b3a89d2940.dim_attribute48	639329280762617088	ddea2a2f150145809ef3d4d9f82cb778	2026-12-15 10:41:16.281289
81131d33f71a41ba8a18066cf9f67afb|dw_a5b3a89d2940.dim_attribute49	639329280764355785	e89b7c17f0c54036aabe6eba039d4ada	2026-12-15 10:41:16.454395
b86e2721af2a4b97bb1cb33fd694cd2b|dw_a5b3a89d2940.fact_movement	639329280766277095	ec3ef1de25114de1bae2579b9d5b2fb7	2026-12-15 10:41:23.242937
22690391721e433a8be1b750180093e4|dw_a5b3a89d2940.fact_movement	639329281052801792	5c03d915dbaa46d6b8833036a1022efb	2026-12-15 10:41:49.762327
4fc23d4b998b4c84aff73b584951a92c|dw_a5b3a89d2940.agg_movementmonthly	639329281099867847	ce570fbf2ed0416c94928aeff9e29c4d	2026-12-15 10:41:54.006682
\.


--
-- Data for Name: daxora_load_ledger; Type: TABLE DATA; Schema: dw_a5b3a89d2940; Owner: -
--

COPY dw_a5b3a89d2940.daxora_load_ledger (fence_key, load_key, attempt_id, epoch, watermark, rows_inserted, rows_updated, rows_deleted, committed_at) FROM stdin;
013063f5c47e43cdb14e38345f577e45|dw_a5b3a89d2940.dim_attribute1	1dc5cb5823574b4da6ab258e8ef01006	1dc5cb5823574b4da6ab258e8ef01006	639329280671458607	\N	5	0	0	2026-12-15 10:41:07.431839
5b09262d830548ecbf512f4a693ce839|dw_a5b3a89d2940.dim_attribute2	235cd8e8293a4492b7418605436473b5	235cd8e8293a4492b7418605436473b5	639329280679194302	\N	5	0	0	2026-12-15 10:41:07.938458
d1879a8708d14ecbbfc6d9aebf5f7b5a|dw_a5b3a89d2940.dim_attribute3	2b30b89694ba4a2fb71ce89e505c3264	2b30b89694ba4a2fb71ce89e505c3264	639329280680961079	\N	5	0	0	2026-12-15 10:41:08.112139
753cfebc4cb14574a21cee9a9ff449c3|dw_a5b3a89d2940.dim_attribute4	d5cd29763964424a9b03c5589ca6a24d	d5cd29763964424a9b03c5589ca6a24d	639329280682620507	\N	5	0	0	2026-12-15 10:41:08.282049
06ebe4b4798649b98cc7f44c05dd28d4|dw_a5b3a89d2940.dim_attribute5	c83dc927233f4a289401ad7c212e4cc0	c83dc927233f4a289401ad7c212e4cc0	639329280684747641	\N	5	0	0	2026-12-15 10:41:08.488723
1240c63c2ff04ba9a29f1dd61182d069|dw_a5b3a89d2940.dim_attribute6	a933f29fab494aaba2691d665d011feb	a933f29fab494aaba2691d665d011feb	639329280686504635	\N	5	0	0	2026-12-15 10:41:08.687324
e21e10297ea94a15ab2978268d726d1c|dw_a5b3a89d2940.dim_attribute7	3aac908bd69146e2b35673ce7834a362	3aac908bd69146e2b35673ce7834a362	639329280688501023	\N	5	0	0	2026-12-15 10:41:08.868358
26884b2024404d908929a59ad956723f|dw_a5b3a89d2940.dim_attribute8	09e843f5da3e4f11879599355ae80098	09e843f5da3e4f11879599355ae80098	639329280690317119	\N	5	0	0	2026-12-15 10:41:09.054003
d59bdc59d29c4bc3bf9b79b9c3bd7e34|dw_a5b3a89d2940.dim_attribute9	7c2e2382d8144027a0b9363869a20590	7c2e2382d8144027a0b9363869a20590	639329280691909674	\N	5	0	0	2026-12-15 10:41:09.207269
db6e98fee6b3443f8d031a21b0b34dfa|dw_a5b3a89d2940.dim_attribute10	2f7916afcbe44168a7fb7fe7bff9259b	2f7916afcbe44168a7fb7fe7bff9259b	639329280693432692	\N	5	0	0	2026-12-15 10:41:09.36021
b2f510ee341b4d9b9484c50b5310f2c8|dw_a5b3a89d2940.dim_attribute11	426bd72b1d52472f8719e3a029892329	426bd72b1d52472f8719e3a029892329	639329280694929943	\N	5	0	0	2026-12-15 10:41:09.530938
31dc437e82604ad5b153d1b90a7198d0|dw_a5b3a89d2940.dim_attribute12	ccf4820f34f14011944a3d12a311945b	ccf4820f34f14011944a3d12a311945b	639329280696895552	\N	5	0	0	2026-12-15 10:41:09.707098
4d08c0aca15c40269d5ef7dfdb79f1eb|dw_a5b3a89d2940.dim_attribute13	ec7093822ad046a2adb902ac27b3f6cb	ec7093822ad046a2adb902ac27b3f6cb	639329280698461542	\N	5	0	0	2026-12-15 10:41:09.863175
e1b5adbec196454098c2c8e79635dce7|dw_a5b3a89d2940.dim_attribute14	63c1b384147443f0878934d02c5a149c	63c1b384147443f0878934d02c5a149c	639329280700063302	\N	5	0	0	2026-12-15 10:41:10.022392
e85b919de21047aea355bfaf1e38592a|dw_a5b3a89d2940.dim_attribute15	dd788fd7e3474c07a12f6e355ef871b9	dd788fd7e3474c07a12f6e355ef871b9	639329280701611870	\N	5	0	0	2026-12-15 10:41:10.178574
48885f20cf1449c1b02d997abbd2ed33|dw_a5b3a89d2940.dim_attribute16	8c0cc832b8eb4566a92b681344ec2e8c	8c0cc832b8eb4566a92b681344ec2e8c	639329280703328182	\N	5	0	0	2026-12-15 10:41:10.355524
6a67ac38e71540059d765d9baf905384|dw_a5b3a89d2940.dim_attribute17	09c790d5b0734c569803ea2c5e2e5715	09c790d5b0734c569803ea2c5e2e5715	639329280705232414	\N	5	0	0	2026-12-15 10:41:10.548356
fb34e7b1747d46bfa7ed7fdcc058d8b1|dw_a5b3a89d2940.dim_attribute18	ee79d25d2e5d488d834f9e1d819e4369	ee79d25d2e5d488d834f9e1d819e4369	639329280706978251	\N	5	0	0	2026-12-15 10:41:10.719669
7e2bb9519d114dfc9b62a4623f98abfd|dw_a5b3a89d2940.dim_attribute19	cc41a7ca6c6e48a1a625ab62cf0c33bd	cc41a7ca6c6e48a1a625ab62cf0c33bd	639329280709055541	\N	5	0	0	2026-12-15 10:41:10.938693
818ad34f050049f29205de8851d7a3c4|dw_a5b3a89d2940.dim_attribute20	483c232394424272b512a890a3850842	483c232394424272b512a890a3850842	639329280711209459	\N	5	0	0	2026-12-15 10:41:11.148948
14c32ce6c672448aa4af1b2a25d216d5|dw_a5b3a89d2940.dim_attribute21	6190871f314445b4ad9716d520942e37	6190871f314445b4ad9716d520942e37	639329280713220748	\N	5	0	0	2026-12-15 10:41:11.34032
353b920c7fd64d29bca576aa4a558d11|dw_a5b3a89d2940.dim_attribute22	f055e7d66d5540508e7ecf76836db239	f055e7d66d5540508e7ecf76836db239	639329280715074188	\N	5	0	0	2026-12-15 10:41:11.533738
772dc02ebf4744aebda1c3f535f8d27a|dw_a5b3a89d2940.dim_attribute23	f70e7826f9d84677a9dc87aaecc9e7dd	f70e7826f9d84677a9dc87aaecc9e7dd	639329280717301680	\N	5	0	0	2026-12-15 10:41:11.744794
4722c195cb594741a4f7ba590d16081c|dw_a5b3a89d2940.dim_attribute24	353c51b9baa34dd49658867ac4217d53	353c51b9baa34dd49658867ac4217d53	639329280718678836	\N	5	0	0	2026-12-15 10:41:11.884702
fb39874cbf9b489eab2fbcef29097fed|dw_a5b3a89d2940.dim_attribute25	bc123fcc3275484d81c244677e13e5fc	bc123fcc3275484d81c244677e13e5fc	639329280720410938	\N	5	0	0	2026-12-15 10:41:12.055804
9fc978c874e446e2be3d62b7e91a89e7|dw_a5b3a89d2940.dim_attribute26	37f68b21fd5d4dbb9769d17c49bd1f62	37f68b21fd5d4dbb9769d17c49bd1f62	639329280721894791	\N	5	0	0	2026-12-15 10:41:12.21843
b66011f4fb194c99ab53526f7f1bdecb|dw_a5b3a89d2940.dim_attribute27	61f62f79fac743f7baf20e3c93e6a9f8	61f62f79fac743f7baf20e3c93e6a9f8	639329280723459923	\N	5	0	0	2026-12-15 10:41:12.363776
ade8fa4bccbe419badf9b573552b5bc3|dw_a5b3a89d2940.dim_attribute28	2244f48c7db749a2b8c4097419e21f41	2244f48c7db749a2b8c4097419e21f41	639329280724963146	\N	5	0	0	2026-12-15 10:41:12.51058
17a103453c5b4dec82239cb1def16dd8|dw_a5b3a89d2940.dim_attribute29	ece0cc591dd34b6e8c63f6736f042ada	ece0cc591dd34b6e8c63f6736f042ada	639329280726260193	\N	5	0	0	2026-12-15 10:41:12.640243
71951e10159f4ae78a746f30134a3c75|dw_a5b3a89d2940.dim_attribute30	8819c4504ab741689e5a0b9b1e3b4a82	8819c4504ab741689e5a0b9b1e3b4a82	639329280727620261	\N	5	0	0	2026-12-15 10:41:12.778466
44acb0fd3b3548b09bdb52ccd5d61ae2|dw_a5b3a89d2940.dim_attribute31	5b53fb1db73c411899dd19239b784a76	5b53fb1db73c411899dd19239b784a76	639329280729391238	\N	5	0	0	2026-12-15 10:41:12.954497
b6604955fb144733a19be3b5030b0ed2|dw_a5b3a89d2940.dim_attribute32	0977d459ae944a719ceab87cb69811ae	0977d459ae944a719ceab87cb69811ae	639329280730664153	\N	5	0	0	2026-12-15 10:41:13.082336
cf13ff82ec924e06b8a74dd72c7c54a1|dw_a5b3a89d2940.dim_attribute33	786f7aef5909489caf7f5504a5e8d0c5	786f7aef5909489caf7f5504a5e8d0c5	639329280732129428	\N	5	0	0	2026-12-15 10:41:13.227957
6aeceadc1f244a40904e5285ebff7237|dw_a5b3a89d2940.dim_attribute34	aba8b7df415447c79455a16d0fd9ee75	aba8b7df415447c79455a16d0fd9ee75	639329280733568808	\N	5	0	0	2026-12-15 10:41:13.373649
89d8de92eae249959ec8357bbc55040b|dw_a5b3a89d2940.dim_attribute35	0e798bbaaaca47af9168d9819f8aac4e	0e798bbaaaca47af9168d9819f8aac4e	639329280735041742	\N	5	0	0	2026-12-15 10:41:13.53107
81ef57b81d8a41c0bc96d65201660f5a|dw_a5b3a89d2940.dim_attribute36	c1ef164b898147078e7393dbe05ff1ea	c1ef164b898147078e7393dbe05ff1ea	639329280736859253	\N	5	0	0	2026-12-15 10:41:13.71672
26d9964c965f4f3793b1621eca32dac1|dw_a5b3a89d2940.dim_attribute37	d438558c53d14718950f97d2a5a0cddc	d438558c53d14718950f97d2a5a0cddc	639329280738902628	\N	5	0	0	2026-12-15 10:41:13.911995
0bc596815edd4bbe8d2058b27cb8c766|dw_a5b3a89d2940.dim_attribute38	9940185b3f0c4614a34d742cfd7e7dc4	9940185b3f0c4614a34d742cfd7e7dc4	639329280741292898	\N	5	0	0	2026-12-15 10:41:14.154685
3fd9bb24af664089830af915a3b6b5b9|dw_a5b3a89d2940.dim_attribute39	5bf4be2e0b254dfaa19f3431fb0a5200	5bf4be2e0b254dfaa19f3431fb0a5200	639329280743557532	\N	5	0	0	2026-12-15 10:41:14.388252
c91f108a8d1340808245783d4f987898|dw_a5b3a89d2940.dim_attribute41	b83d29d2e12540eeb3c10cda13dc06e7	b83d29d2e12540eeb3c10cda13dc06e7	639329280747925446	\N	5	0	0	2026-12-15 10:41:14.832264
b5a487f027cc458bb1a2951ef4b36887|dw_a5b3a89d2940.dim_attribute43	29f8a14d90ce4fdea50238a096ada594	29f8a14d90ce4fdea50238a096ada594	639329280751644320	\N	5	0	0	2026-12-15 10:41:15.184757
be2f623742914204aa054ea7f82fd24f|dw_a5b3a89d2940.dim_attribute45	9beaa64dbb4f4ad7a053043e52d90a8d	9beaa64dbb4f4ad7a053043e52d90a8d	639329280755856982	\N	5	0	0	2026-12-15 10:41:15.611052
e97ddc90efe6474fa3983917271e219a|dw_a5b3a89d2940.dim_attribute47	c94e5713ad7b49298b868e96deb32508	c94e5713ad7b49298b868e96deb32508	639329280760308826	\N	5	0	0	2026-12-15 10:41:16.081964
81131d33f71a41ba8a18066cf9f67afb|dw_a5b3a89d2940.dim_attribute49	e89b7c17f0c54036aabe6eba039d4ada	e89b7c17f0c54036aabe6eba039d4ada	639329280764355785	\N	5	0	0	2026-12-15 10:41:16.454395
22690391721e433a8be1b750180093e4|dw_a5b3a89d2940.fact_movement	5c03d915dbaa46d6b8833036a1022efb	5c03d915dbaa46d6b8833036a1022efb	639329281052801792	12	0	0	0	2026-12-15 10:41:49.762327
7fed69ded6344677a7333304f2a2e6a2|dw_a5b3a89d2940.dim_attribute40	b56344a2c31b4d47ac82ce0227a0bca7	b56344a2c31b4d47ac82ce0227a0bca7	639329280745573765	\N	5	0	0	2026-12-15 10:41:14.59903
d5ffcacbeba14648aa8417e11a5183d5|dw_a5b3a89d2940.dim_attribute42	39ae51eac22a4694825974da93712499	39ae51eac22a4694825974da93712499	639329280749947456	\N	5	0	0	2026-12-15 10:41:15.010221
50c93204fda24e6bb7fb1a1644ac9c87|dw_a5b3a89d2940.dim_attribute44	4cc292057497405f8c7dbe912f7bedb9	4cc292057497405f8c7dbe912f7bedb9	639329280753666429	\N	5	0	0	2026-12-15 10:41:15.39613
05509e49d1404544a02e3219ffdf15de|dw_a5b3a89d2940.dim_attribute46	80fd27d24996453a9cbc284ecde0ce2f	80fd27d24996453a9cbc284ecde0ce2f	639329280758004148	\N	5	0	0	2026-12-15 10:41:15.836082
8994d04a2cb046879fb59469a45eba28|dw_a5b3a89d2940.dim_attribute48	ddea2a2f150145809ef3d4d9f82cb778	ddea2a2f150145809ef3d4d9f82cb778	639329280762617088	\N	5	0	0	2026-12-15 10:41:16.281289
b86e2721af2a4b97bb1cb33fd694cd2b|dw_a5b3a89d2940.fact_movement	ec3ef1de25114de1bae2579b9d5b2fb7	ec3ef1de25114de1bae2579b9d5b2fb7	639329280766277095	\N	10	0	0	2026-12-15 10:41:23.242937
4fc23d4b998b4c84aff73b584951a92c|dw_a5b3a89d2940.agg_movementmonthly	043380f098d14a70af1c3ced4f0601be	043380f098d14a70af1c3ced4f0601be	639329280834436337	\N	5	0	0	2026-12-15 10:41:28.571538
22690391721e433a8be1b750180093e4|dw_a5b3a89d2940.fact_movement	e2fa5dcf884e4fd398819cf04fd258f4	e2fa5dcf884e4fd398819cf04fd258f4	639329280963983539	10	0	10	0	2026-12-15 10:41:40.346596
22690391721e433a8be1b750180093e4|dw_a5b3a89d2940.fact_movement	2506d9aba14b4459bc08e8465e57e5c9	2506d9aba14b4459bc08e8465e57e5c9	639329281005855229	12	1	1	0	2026-12-15 10:41:45.079574
4fc23d4b998b4c84aff73b584951a92c|dw_a5b3a89d2940.agg_movementmonthly	ce570fbf2ed0416c94928aeff9e29c4d	ce570fbf2ed0416c94928aeff9e29c4d	639329281099867847	\N	6	0	0	2026-12-15 10:41:54.006682
\.


--
-- Data for Name: attribute_1; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_1 (id, label) FROM stdin;
101	Area 1
102	Area 2
103	Area 3
104	Area 4
105	Area 5
\.


--
-- Data for Name: attribute_10; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_10 (id, label) FROM stdin;
1001	Area 1
1002	Area 2
1003	Area 3
1004	Area 4
1005	Area 5
\.


--
-- Data for Name: attribute_11; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_11 (id, label) FROM stdin;
1101	Area 1
1102	Area 2
1103	Area 3
1104	Area 4
1105	Area 5
\.


--
-- Data for Name: attribute_12; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_12 (id, label) FROM stdin;
1201	Area 1
1202	Area 2
1203	Area 3
1204	Area 4
1205	Area 5
\.


--
-- Data for Name: attribute_13; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_13 (id, label) FROM stdin;
1301	Area 1
1302	Area 2
1303	Area 3
1304	Area 4
1305	Area 5
\.


--
-- Data for Name: attribute_14; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_14 (id, label) FROM stdin;
1401	Area 1
1402	Area 2
1403	Area 3
1404	Area 4
1405	Area 5
\.


--
-- Data for Name: attribute_15; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_15 (id, label) FROM stdin;
1501	Area 1
1502	Area 2
1503	Area 3
1504	Area 4
1505	Area 5
\.


--
-- Data for Name: attribute_16; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_16 (id, label) FROM stdin;
1601	Area 1
1602	Area 2
1603	Area 3
1604	Area 4
1605	Area 5
\.


--
-- Data for Name: attribute_17; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_17 (id, label) FROM stdin;
1701	Area 1
1702	Area 2
1703	Area 3
1704	Area 4
1705	Area 5
\.


--
-- Data for Name: attribute_18; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_18 (id, label) FROM stdin;
1801	Area 1
1802	Area 2
1803	Area 3
1804	Area 4
1805	Area 5
\.


--
-- Data for Name: attribute_19; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_19 (id, label) FROM stdin;
1901	Area 1
1902	Area 2
1903	Area 3
1904	Area 4
1905	Area 5
\.


--
-- Data for Name: attribute_2; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_2 (id, label) FROM stdin;
201	Area 1
202	Area 2
203	Area 3
204	Area 4
205	Area 5
\.


--
-- Data for Name: attribute_20; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_20 (id, label) FROM stdin;
2001	Area 1
2002	Area 2
2003	Area 3
2004	Area 4
2005	Area 5
\.


--
-- Data for Name: attribute_21; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_21 (id, label) FROM stdin;
2101	Area 1
2102	Area 2
2103	Area 3
2104	Area 4
2105	Area 5
\.


--
-- Data for Name: attribute_22; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_22 (id, label) FROM stdin;
2201	Area 1
2202	Area 2
2203	Area 3
2204	Area 4
2205	Area 5
\.


--
-- Data for Name: attribute_23; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_23 (id, label) FROM stdin;
2301	Area 1
2302	Area 2
2303	Area 3
2304	Area 4
2305	Area 5
\.


--
-- Data for Name: attribute_24; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_24 (id, label) FROM stdin;
2401	Area 1
2402	Area 2
2403	Area 3
2404	Area 4
2405	Area 5
\.


--
-- Data for Name: attribute_25; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_25 (id, label) FROM stdin;
2501	Area 1
2502	Area 2
2503	Area 3
2504	Area 4
2505	Area 5
\.


--
-- Data for Name: attribute_26; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_26 (id, label) FROM stdin;
2601	Area 1
2602	Area 2
2603	Area 3
2604	Area 4
2605	Area 5
\.


--
-- Data for Name: attribute_27; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_27 (id, label) FROM stdin;
2701	Area 1
2702	Area 2
2703	Area 3
2704	Area 4
2705	Area 5
\.


--
-- Data for Name: attribute_28; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_28 (id, label) FROM stdin;
2801	Area 1
2802	Area 2
2803	Area 3
2804	Area 4
2805	Area 5
\.


--
-- Data for Name: attribute_29; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_29 (id, label) FROM stdin;
2901	Area 1
2902	Area 2
2903	Area 3
2904	Area 4
2905	Area 5
\.


--
-- Data for Name: attribute_3; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_3 (id, label) FROM stdin;
301	Area 1
302	Area 2
303	Area 3
304	Area 4
305	Area 5
\.


--
-- Data for Name: attribute_30; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_30 (id, label) FROM stdin;
3001	Area 1
3002	Area 2
3003	Area 3
3004	Area 4
3005	Area 5
\.


--
-- Data for Name: attribute_31; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_31 (id, label) FROM stdin;
3101	Area 1
3102	Area 2
3103	Area 3
3104	Area 4
3105	Area 5
\.


--
-- Data for Name: attribute_32; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_32 (id, label) FROM stdin;
3201	Area 1
3202	Area 2
3203	Area 3
3204	Area 4
3205	Area 5
\.


--
-- Data for Name: attribute_33; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_33 (id, label) FROM stdin;
3301	Area 1
3302	Area 2
3303	Area 3
3304	Area 4
3305	Area 5
\.


--
-- Data for Name: attribute_34; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_34 (id, label) FROM stdin;
3401	Area 1
3402	Area 2
3403	Area 3
3404	Area 4
3405	Area 5
\.


--
-- Data for Name: attribute_35; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_35 (id, label) FROM stdin;
3501	Area 1
3502	Area 2
3503	Area 3
3504	Area 4
3505	Area 5
\.


--
-- Data for Name: attribute_36; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_36 (id, label) FROM stdin;
3601	Area 1
3602	Area 2
3603	Area 3
3604	Area 4
3605	Area 5
\.


--
-- Data for Name: attribute_37; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_37 (id, label) FROM stdin;
3701	Area 1
3702	Area 2
3703	Area 3
3704	Area 4
3705	Area 5
\.


--
-- Data for Name: attribute_38; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_38 (id, label) FROM stdin;
3801	Area 1
3802	Area 2
3803	Area 3
3804	Area 4
3805	Area 5
\.


--
-- Data for Name: attribute_39; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_39 (id, label) FROM stdin;
3901	Area 1
3902	Area 2
3903	Area 3
3904	Area 4
3905	Area 5
\.


--
-- Data for Name: attribute_4; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_4 (id, label) FROM stdin;
401	Area 1
402	Area 2
403	Area 3
404	Area 4
405	Area 5
\.


--
-- Data for Name: attribute_40; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_40 (id, label) FROM stdin;
4001	Area 1
4002	Area 2
4003	Area 3
4004	Area 4
4005	Area 5
\.


--
-- Data for Name: attribute_41; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_41 (id, label) FROM stdin;
4101	Area 1
4102	Area 2
4103	Area 3
4104	Area 4
4105	Area 5
\.


--
-- Data for Name: attribute_42; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_42 (id, label) FROM stdin;
4201	Area 1
4202	Area 2
4203	Area 3
4204	Area 4
4205	Area 5
\.


--
-- Data for Name: attribute_43; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_43 (id, label) FROM stdin;
4301	Area 1
4302	Area 2
4303	Area 3
4304	Area 4
4305	Area 5
\.


--
-- Data for Name: attribute_44; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_44 (id, label) FROM stdin;
4401	Area 1
4402	Area 2
4403	Area 3
4404	Area 4
4405	Area 5
\.


--
-- Data for Name: attribute_45; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_45 (id, label) FROM stdin;
4501	Area 1
4502	Area 2
4503	Area 3
4504	Area 4
4505	Area 5
\.


--
-- Data for Name: attribute_46; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_46 (id, label) FROM stdin;
4601	Area 1
4602	Area 2
4603	Area 3
4604	Area 4
4605	Area 5
\.


--
-- Data for Name: attribute_47; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_47 (id, label) FROM stdin;
4701	Area 1
4702	Area 2
4703	Area 3
4704	Area 4
4705	Area 5
\.


--
-- Data for Name: attribute_48; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_48 (id, label) FROM stdin;
4801	Area 1
4802	Area 2
4803	Area 3
4804	Area 4
4805	Area 5
\.


--
-- Data for Name: attribute_49; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_49 (id, label) FROM stdin;
4901	Area 1
4902	Area 2
4903	Area 3
4904	Area 4
4905	Area 5
\.


--
-- Data for Name: attribute_5; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_5 (id, label) FROM stdin;
501	Area 1
502	Area 2
503	Area 3
504	Area 4
505	Area 5
\.


--
-- Data for Name: attribute_6; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_6 (id, label) FROM stdin;
601	Area 1
602	Area 2
603	Area 3
604	Area 4
605	Area 5
\.


--
-- Data for Name: attribute_7; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_7 (id, label) FROM stdin;
701	Area 1
702	Area 2
703	Area 3
704	Area 4
705	Area 5
\.


--
-- Data for Name: attribute_8; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_8 (id, label) FROM stdin;
801	Area 1
802	Area 2
803	Area 3
804	Area 4
805	Area 5
\.


--
-- Data for Name: attribute_9; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.attribute_9 (id, label) FROM stdin;
901	Area 1
902	Area 2
903	Area 3
904	Area 4
905	Area 5
\.


--
-- Data for Name: movement; Type: TABLE DATA; Schema: src_a5b3a89d2940; Owner: -
--

COPY src_a5b3a89d2940.movement (event_id, amount, revision, posted_on, attribute_1_ref, attribute_2_ref, attribute_3_ref, attribute_4_ref, attribute_5_ref, attribute_6_ref, attribute_7_ref, attribute_8_ref, attribute_9_ref, attribute_10_ref, attribute_11_ref, attribute_12_ref, attribute_13_ref, attribute_14_ref, attribute_15_ref, attribute_16_ref, attribute_17_ref, attribute_18_ref, attribute_19_ref, attribute_20_ref, attribute_21_ref, attribute_22_ref, attribute_23_ref, attribute_24_ref, attribute_25_ref, attribute_26_ref, attribute_27_ref, attribute_28_ref, attribute_29_ref, attribute_30_ref, attribute_31_ref, attribute_32_ref, attribute_33_ref, attribute_34_ref, attribute_35_ref, attribute_36_ref, attribute_37_ref, attribute_38_ref, attribute_39_ref, attribute_40_ref, attribute_41_ref, attribute_42_ref, attribute_43_ref, attribute_44_ref, attribute_45_ref, attribute_46_ref, attribute_47_ref, attribute_48_ref, attribute_49_ref) FROM stdin;
2	21.50	2	2025-01-03	102	202	302	402	502	602	702	802	902	1002	1102	1202	1302	1402	1502	1602	1702	1802	1902	2002	2102	2202	2302	2402	2502	2602	2702	2802	2902	3002	3102	3202	3302	3402	3502	3602	3702	3802	3902	4002	4102	4202	4302	4402	4502	4602	4702	4802	4902
3	3.75	3	2025-01-04	103	203	303	403	503	603	703	803	903	1003	1103	1203	1303	1403	1503	1603	1703	1803	1903	2003	2103	2203	2303	2403	2503	2603	2703	2803	2903	3003	3103	3203	3303	3403	3503	3603	3703	3803	3903	4003	4103	4203	4303	4403	4503	4603	4703	4803	4903
4	-4.00	4	2025-01-05	104	204	304	404	504	604	704	804	904	1004	1104	1204	1304	1404	1504	1604	1704	1804	1904	2004	2104	2204	2304	2404	2504	2604	2704	2804	2904	3004	3104	3204	3304	3404	3504	3604	3704	3804	3904	4004	4104	4204	4304	4404	4504	4604	4704	4804	4904
5	5.00	5	2025-01-06	105	205	305	405	505	605	705	805	905	1005	1105	1205	1305	1405	1505	1605	1705	1805	1905	2005	2105	2205	2305	2405	2505	2605	2705	2805	2905	3005	3105	3205	3305	3405	3505	3605	3705	3805	3905	4005	4105	4205	4305	4405	4505	4605	4705	4805	4905
6	10.25	6	2025-01-07	101	201	301	401	501	601	701	801	901	1001	1101	1201	1301	1401	1501	1601	1701	1801	1901	2001	2101	2201	2301	2401	2501	2601	2701	2801	2901	3001	3101	3201	3301	3401	3501	3601	3701	3801	3901	4001	4101	4201	4301	4401	4501	4601	4701	4801	4901
7	0.25	7	2025-01-08	102	202	302	402	502	602	702	802	902	1002	1102	1202	1302	1402	1502	1602	1702	1802	1902	2002	2102	2202	2302	2402	2502	2602	2702	2802	2902	3002	3102	3202	3302	3402	3502	3602	3702	3802	3902	4002	4102	4202	4302	4402	4502	4602	4702	4802	4902
8	12.00	8	2025-01-09	103	203	303	403	503	603	703	803	903	1003	1103	1203	1303	1403	1503	1603	1703	1803	1903	2003	2103	2203	2303	2403	2503	2603	2703	2803	2903	3003	3103	3203	3303	3403	3503	3603	3703	3803	3903	4003	4103	4203	4303	4403	4503	4603	4703	4803	4903
9	50.00	9	2025-01-10	104	204	304	404	504	604	704	804	904	1004	1104	1204	1304	1404	1504	1604	1704	1804	1904	2004	2104	2204	2304	2404	2504	2604	2704	2804	2904	3004	3104	3204	3304	3404	3504	3604	3704	3804	3904	4004	4104	4204	4304	4404	4504	4604	4704	4804	4904
10	1.00	10	2025-01-11	105	205	305	405	505	605	705	805	905	1005	1105	1205	1305	1405	1505	1605	1705	1805	1905	2005	2105	2205	2305	2405	2505	2605	2705	2805	2905	3005	3105	3205	3305	3405	3505	3605	3705	3805	3905	4005	4105	4205	4305	4405	4505	4605	4705	4805	4905
1	20.25	11	2025-01-02	101	201	301	401	501	601	701	801	901	1001	1101	1201	1301	1401	1501	1601	1701	1801	1901	2001	2101	2201	2301	2401	2501	2601	2701	2801	2901	3001	3101	3201	3301	3401	3501	3601	3701	3801	3901	4001	4101	4201	4301	4401	4501	4601	4701	4801	4901
11	7.50	12	2024-12-01	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N	\N
\.


--
-- Name: Dim_Attribute10 Dim_Attribute10_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute10"
    ADD CONSTRAINT "Dim_Attribute10_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute11 Dim_Attribute11_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute11"
    ADD CONSTRAINT "Dim_Attribute11_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute12 Dim_Attribute12_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute12"
    ADD CONSTRAINT "Dim_Attribute12_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute13 Dim_Attribute13_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute13"
    ADD CONSTRAINT "Dim_Attribute13_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute14 Dim_Attribute14_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute14"
    ADD CONSTRAINT "Dim_Attribute14_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute15 Dim_Attribute15_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute15"
    ADD CONSTRAINT "Dim_Attribute15_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute16 Dim_Attribute16_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute16"
    ADD CONSTRAINT "Dim_Attribute16_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute17 Dim_Attribute17_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute17"
    ADD CONSTRAINT "Dim_Attribute17_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute18 Dim_Attribute18_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute18"
    ADD CONSTRAINT "Dim_Attribute18_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute19 Dim_Attribute19_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute19"
    ADD CONSTRAINT "Dim_Attribute19_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute1 Dim_Attribute1_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute1"
    ADD CONSTRAINT "Dim_Attribute1_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute20 Dim_Attribute20_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute20"
    ADD CONSTRAINT "Dim_Attribute20_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute21 Dim_Attribute21_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute21"
    ADD CONSTRAINT "Dim_Attribute21_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute22 Dim_Attribute22_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute22"
    ADD CONSTRAINT "Dim_Attribute22_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute23 Dim_Attribute23_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute23"
    ADD CONSTRAINT "Dim_Attribute23_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute24 Dim_Attribute24_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute24"
    ADD CONSTRAINT "Dim_Attribute24_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute25 Dim_Attribute25_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute25"
    ADD CONSTRAINT "Dim_Attribute25_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute26 Dim_Attribute26_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute26"
    ADD CONSTRAINT "Dim_Attribute26_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute27 Dim_Attribute27_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute27"
    ADD CONSTRAINT "Dim_Attribute27_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute28 Dim_Attribute28_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute28"
    ADD CONSTRAINT "Dim_Attribute28_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute29 Dim_Attribute29_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute29"
    ADD CONSTRAINT "Dim_Attribute29_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute2 Dim_Attribute2_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute2"
    ADD CONSTRAINT "Dim_Attribute2_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute30 Dim_Attribute30_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute30"
    ADD CONSTRAINT "Dim_Attribute30_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute31 Dim_Attribute31_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute31"
    ADD CONSTRAINT "Dim_Attribute31_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute32 Dim_Attribute32_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute32"
    ADD CONSTRAINT "Dim_Attribute32_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute33 Dim_Attribute33_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute33"
    ADD CONSTRAINT "Dim_Attribute33_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute34 Dim_Attribute34_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute34"
    ADD CONSTRAINT "Dim_Attribute34_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute35 Dim_Attribute35_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute35"
    ADD CONSTRAINT "Dim_Attribute35_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute36 Dim_Attribute36_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute36"
    ADD CONSTRAINT "Dim_Attribute36_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute37 Dim_Attribute37_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute37"
    ADD CONSTRAINT "Dim_Attribute37_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute38 Dim_Attribute38_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute38"
    ADD CONSTRAINT "Dim_Attribute38_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute39 Dim_Attribute39_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute39"
    ADD CONSTRAINT "Dim_Attribute39_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute3 Dim_Attribute3_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute3"
    ADD CONSTRAINT "Dim_Attribute3_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute40 Dim_Attribute40_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute40"
    ADD CONSTRAINT "Dim_Attribute40_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute41 Dim_Attribute41_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute41"
    ADD CONSTRAINT "Dim_Attribute41_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute42 Dim_Attribute42_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute42"
    ADD CONSTRAINT "Dim_Attribute42_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute43 Dim_Attribute43_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute43"
    ADD CONSTRAINT "Dim_Attribute43_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute44 Dim_Attribute44_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute44"
    ADD CONSTRAINT "Dim_Attribute44_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute45 Dim_Attribute45_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute45"
    ADD CONSTRAINT "Dim_Attribute45_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute46 Dim_Attribute46_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute46"
    ADD CONSTRAINT "Dim_Attribute46_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute47 Dim_Attribute47_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute47"
    ADD CONSTRAINT "Dim_Attribute47_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute48 Dim_Attribute48_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute48"
    ADD CONSTRAINT "Dim_Attribute48_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute49 Dim_Attribute49_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute49"
    ADD CONSTRAINT "Dim_Attribute49_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute4 Dim_Attribute4_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute4"
    ADD CONSTRAINT "Dim_Attribute4_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute5 Dim_Attribute5_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute5"
    ADD CONSTRAINT "Dim_Attribute5_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute6 Dim_Attribute6_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute6"
    ADD CONSTRAINT "Dim_Attribute6_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute7 Dim_Attribute7_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute7"
    ADD CONSTRAINT "Dim_Attribute7_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute8 Dim_Attribute8_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute8"
    ADD CONSTRAINT "Dim_Attribute8_pkey" PRIMARY KEY ("Id");


--
-- Name: Dim_Attribute9 Dim_Attribute9_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940."Dim_Attribute9"
    ADD CONSTRAINT "Dim_Attribute9_pkey" PRIMARY KEY ("Id");


--
-- Name: daxora_load_fence daxora_load_fence_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940.daxora_load_fence
    ADD CONSTRAINT daxora_load_fence_pkey PRIMARY KEY (fence_key);


--
-- Name: daxora_load_ledger daxora_load_ledger_pkey; Type: CONSTRAINT; Schema: dw_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY dw_a5b3a89d2940.daxora_load_ledger
    ADD CONSTRAINT daxora_load_ledger_pkey PRIMARY KEY (fence_key, load_key);


--
-- Name: attribute_10 attribute_10_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_10
    ADD CONSTRAINT attribute_10_pkey PRIMARY KEY (id);


--
-- Name: attribute_11 attribute_11_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_11
    ADD CONSTRAINT attribute_11_pkey PRIMARY KEY (id);


--
-- Name: attribute_12 attribute_12_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_12
    ADD CONSTRAINT attribute_12_pkey PRIMARY KEY (id);


--
-- Name: attribute_13 attribute_13_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_13
    ADD CONSTRAINT attribute_13_pkey PRIMARY KEY (id);


--
-- Name: attribute_14 attribute_14_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_14
    ADD CONSTRAINT attribute_14_pkey PRIMARY KEY (id);


--
-- Name: attribute_15 attribute_15_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_15
    ADD CONSTRAINT attribute_15_pkey PRIMARY KEY (id);


--
-- Name: attribute_16 attribute_16_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_16
    ADD CONSTRAINT attribute_16_pkey PRIMARY KEY (id);


--
-- Name: attribute_17 attribute_17_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_17
    ADD CONSTRAINT attribute_17_pkey PRIMARY KEY (id);


--
-- Name: attribute_18 attribute_18_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_18
    ADD CONSTRAINT attribute_18_pkey PRIMARY KEY (id);


--
-- Name: attribute_19 attribute_19_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_19
    ADD CONSTRAINT attribute_19_pkey PRIMARY KEY (id);


--
-- Name: attribute_1 attribute_1_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_1
    ADD CONSTRAINT attribute_1_pkey PRIMARY KEY (id);


--
-- Name: attribute_20 attribute_20_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_20
    ADD CONSTRAINT attribute_20_pkey PRIMARY KEY (id);


--
-- Name: attribute_21 attribute_21_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_21
    ADD CONSTRAINT attribute_21_pkey PRIMARY KEY (id);


--
-- Name: attribute_22 attribute_22_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_22
    ADD CONSTRAINT attribute_22_pkey PRIMARY KEY (id);


--
-- Name: attribute_23 attribute_23_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_23
    ADD CONSTRAINT attribute_23_pkey PRIMARY KEY (id);


--
-- Name: attribute_24 attribute_24_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_24
    ADD CONSTRAINT attribute_24_pkey PRIMARY KEY (id);


--
-- Name: attribute_25 attribute_25_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_25
    ADD CONSTRAINT attribute_25_pkey PRIMARY KEY (id);


--
-- Name: attribute_26 attribute_26_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_26
    ADD CONSTRAINT attribute_26_pkey PRIMARY KEY (id);


--
-- Name: attribute_27 attribute_27_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_27
    ADD CONSTRAINT attribute_27_pkey PRIMARY KEY (id);


--
-- Name: attribute_28 attribute_28_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_28
    ADD CONSTRAINT attribute_28_pkey PRIMARY KEY (id);


--
-- Name: attribute_29 attribute_29_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_29
    ADD CONSTRAINT attribute_29_pkey PRIMARY KEY (id);


--
-- Name: attribute_2 attribute_2_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_2
    ADD CONSTRAINT attribute_2_pkey PRIMARY KEY (id);


--
-- Name: attribute_30 attribute_30_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_30
    ADD CONSTRAINT attribute_30_pkey PRIMARY KEY (id);


--
-- Name: attribute_31 attribute_31_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_31
    ADD CONSTRAINT attribute_31_pkey PRIMARY KEY (id);


--
-- Name: attribute_32 attribute_32_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_32
    ADD CONSTRAINT attribute_32_pkey PRIMARY KEY (id);


--
-- Name: attribute_33 attribute_33_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_33
    ADD CONSTRAINT attribute_33_pkey PRIMARY KEY (id);


--
-- Name: attribute_34 attribute_34_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_34
    ADD CONSTRAINT attribute_34_pkey PRIMARY KEY (id);


--
-- Name: attribute_35 attribute_35_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_35
    ADD CONSTRAINT attribute_35_pkey PRIMARY KEY (id);


--
-- Name: attribute_36 attribute_36_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_36
    ADD CONSTRAINT attribute_36_pkey PRIMARY KEY (id);


--
-- Name: attribute_37 attribute_37_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_37
    ADD CONSTRAINT attribute_37_pkey PRIMARY KEY (id);


--
-- Name: attribute_38 attribute_38_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_38
    ADD CONSTRAINT attribute_38_pkey PRIMARY KEY (id);


--
-- Name: attribute_39 attribute_39_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_39
    ADD CONSTRAINT attribute_39_pkey PRIMARY KEY (id);


--
-- Name: attribute_3 attribute_3_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_3
    ADD CONSTRAINT attribute_3_pkey PRIMARY KEY (id);


--
-- Name: attribute_40 attribute_40_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_40
    ADD CONSTRAINT attribute_40_pkey PRIMARY KEY (id);


--
-- Name: attribute_41 attribute_41_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_41
    ADD CONSTRAINT attribute_41_pkey PRIMARY KEY (id);


--
-- Name: attribute_42 attribute_42_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_42
    ADD CONSTRAINT attribute_42_pkey PRIMARY KEY (id);


--
-- Name: attribute_43 attribute_43_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_43
    ADD CONSTRAINT attribute_43_pkey PRIMARY KEY (id);


--
-- Name: attribute_44 attribute_44_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_44
    ADD CONSTRAINT attribute_44_pkey PRIMARY KEY (id);


--
-- Name: attribute_45 attribute_45_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_45
    ADD CONSTRAINT attribute_45_pkey PRIMARY KEY (id);


--
-- Name: attribute_46 attribute_46_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_46
    ADD CONSTRAINT attribute_46_pkey PRIMARY KEY (id);


--
-- Name: attribute_47 attribute_47_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_47
    ADD CONSTRAINT attribute_47_pkey PRIMARY KEY (id);


--
-- Name: attribute_48 attribute_48_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_48
    ADD CONSTRAINT attribute_48_pkey PRIMARY KEY (id);


--
-- Name: attribute_49 attribute_49_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_49
    ADD CONSTRAINT attribute_49_pkey PRIMARY KEY (id);


--
-- Name: attribute_4 attribute_4_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_4
    ADD CONSTRAINT attribute_4_pkey PRIMARY KEY (id);


--
-- Name: attribute_5 attribute_5_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_5
    ADD CONSTRAINT attribute_5_pkey PRIMARY KEY (id);


--
-- Name: attribute_6 attribute_6_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_6
    ADD CONSTRAINT attribute_6_pkey PRIMARY KEY (id);


--
-- Name: attribute_7 attribute_7_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_7
    ADD CONSTRAINT attribute_7_pkey PRIMARY KEY (id);


--
-- Name: attribute_8 attribute_8_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_8
    ADD CONSTRAINT attribute_8_pkey PRIMARY KEY (id);


--
-- Name: attribute_9 attribute_9_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.attribute_9
    ADD CONSTRAINT attribute_9_pkey PRIMARY KEY (id);


--
-- Name: movement movement_pkey; Type: CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_pkey PRIMARY KEY (event_id);


--
-- Name: movement movement_attribute_10_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_10_ref_fkey FOREIGN KEY (attribute_10_ref) REFERENCES src_a5b3a89d2940.attribute_10(id);


--
-- Name: movement movement_attribute_11_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_11_ref_fkey FOREIGN KEY (attribute_11_ref) REFERENCES src_a5b3a89d2940.attribute_11(id);


--
-- Name: movement movement_attribute_12_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_12_ref_fkey FOREIGN KEY (attribute_12_ref) REFERENCES src_a5b3a89d2940.attribute_12(id);


--
-- Name: movement movement_attribute_13_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_13_ref_fkey FOREIGN KEY (attribute_13_ref) REFERENCES src_a5b3a89d2940.attribute_13(id);


--
-- Name: movement movement_attribute_14_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_14_ref_fkey FOREIGN KEY (attribute_14_ref) REFERENCES src_a5b3a89d2940.attribute_14(id);


--
-- Name: movement movement_attribute_15_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_15_ref_fkey FOREIGN KEY (attribute_15_ref) REFERENCES src_a5b3a89d2940.attribute_15(id);


--
-- Name: movement movement_attribute_16_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_16_ref_fkey FOREIGN KEY (attribute_16_ref) REFERENCES src_a5b3a89d2940.attribute_16(id);


--
-- Name: movement movement_attribute_17_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_17_ref_fkey FOREIGN KEY (attribute_17_ref) REFERENCES src_a5b3a89d2940.attribute_17(id);


--
-- Name: movement movement_attribute_18_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_18_ref_fkey FOREIGN KEY (attribute_18_ref) REFERENCES src_a5b3a89d2940.attribute_18(id);


--
-- Name: movement movement_attribute_19_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_19_ref_fkey FOREIGN KEY (attribute_19_ref) REFERENCES src_a5b3a89d2940.attribute_19(id);


--
-- Name: movement movement_attribute_1_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_1_ref_fkey FOREIGN KEY (attribute_1_ref) REFERENCES src_a5b3a89d2940.attribute_1(id);


--
-- Name: movement movement_attribute_20_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_20_ref_fkey FOREIGN KEY (attribute_20_ref) REFERENCES src_a5b3a89d2940.attribute_20(id);


--
-- Name: movement movement_attribute_21_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_21_ref_fkey FOREIGN KEY (attribute_21_ref) REFERENCES src_a5b3a89d2940.attribute_21(id);


--
-- Name: movement movement_attribute_22_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_22_ref_fkey FOREIGN KEY (attribute_22_ref) REFERENCES src_a5b3a89d2940.attribute_22(id);


--
-- Name: movement movement_attribute_23_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_23_ref_fkey FOREIGN KEY (attribute_23_ref) REFERENCES src_a5b3a89d2940.attribute_23(id);


--
-- Name: movement movement_attribute_24_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_24_ref_fkey FOREIGN KEY (attribute_24_ref) REFERENCES src_a5b3a89d2940.attribute_24(id);


--
-- Name: movement movement_attribute_25_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_25_ref_fkey FOREIGN KEY (attribute_25_ref) REFERENCES src_a5b3a89d2940.attribute_25(id);


--
-- Name: movement movement_attribute_26_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_26_ref_fkey FOREIGN KEY (attribute_26_ref) REFERENCES src_a5b3a89d2940.attribute_26(id);


--
-- Name: movement movement_attribute_27_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_27_ref_fkey FOREIGN KEY (attribute_27_ref) REFERENCES src_a5b3a89d2940.attribute_27(id);


--
-- Name: movement movement_attribute_28_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_28_ref_fkey FOREIGN KEY (attribute_28_ref) REFERENCES src_a5b3a89d2940.attribute_28(id);


--
-- Name: movement movement_attribute_29_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_29_ref_fkey FOREIGN KEY (attribute_29_ref) REFERENCES src_a5b3a89d2940.attribute_29(id);


--
-- Name: movement movement_attribute_2_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_2_ref_fkey FOREIGN KEY (attribute_2_ref) REFERENCES src_a5b3a89d2940.attribute_2(id);


--
-- Name: movement movement_attribute_30_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_30_ref_fkey FOREIGN KEY (attribute_30_ref) REFERENCES src_a5b3a89d2940.attribute_30(id);


--
-- Name: movement movement_attribute_31_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_31_ref_fkey FOREIGN KEY (attribute_31_ref) REFERENCES src_a5b3a89d2940.attribute_31(id);


--
-- Name: movement movement_attribute_32_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_32_ref_fkey FOREIGN KEY (attribute_32_ref) REFERENCES src_a5b3a89d2940.attribute_32(id);


--
-- Name: movement movement_attribute_33_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_33_ref_fkey FOREIGN KEY (attribute_33_ref) REFERENCES src_a5b3a89d2940.attribute_33(id);


--
-- Name: movement movement_attribute_34_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_34_ref_fkey FOREIGN KEY (attribute_34_ref) REFERENCES src_a5b3a89d2940.attribute_34(id);


--
-- Name: movement movement_attribute_35_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_35_ref_fkey FOREIGN KEY (attribute_35_ref) REFERENCES src_a5b3a89d2940.attribute_35(id);


--
-- Name: movement movement_attribute_36_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_36_ref_fkey FOREIGN KEY (attribute_36_ref) REFERENCES src_a5b3a89d2940.attribute_36(id);


--
-- Name: movement movement_attribute_37_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_37_ref_fkey FOREIGN KEY (attribute_37_ref) REFERENCES src_a5b3a89d2940.attribute_37(id);


--
-- Name: movement movement_attribute_38_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_38_ref_fkey FOREIGN KEY (attribute_38_ref) REFERENCES src_a5b3a89d2940.attribute_38(id);


--
-- Name: movement movement_attribute_39_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_39_ref_fkey FOREIGN KEY (attribute_39_ref) REFERENCES src_a5b3a89d2940.attribute_39(id);


--
-- Name: movement movement_attribute_3_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_3_ref_fkey FOREIGN KEY (attribute_3_ref) REFERENCES src_a5b3a89d2940.attribute_3(id);


--
-- Name: movement movement_attribute_40_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_40_ref_fkey FOREIGN KEY (attribute_40_ref) REFERENCES src_a5b3a89d2940.attribute_40(id);


--
-- Name: movement movement_attribute_41_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_41_ref_fkey FOREIGN KEY (attribute_41_ref) REFERENCES src_a5b3a89d2940.attribute_41(id);


--
-- Name: movement movement_attribute_42_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_42_ref_fkey FOREIGN KEY (attribute_42_ref) REFERENCES src_a5b3a89d2940.attribute_42(id);


--
-- Name: movement movement_attribute_43_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_43_ref_fkey FOREIGN KEY (attribute_43_ref) REFERENCES src_a5b3a89d2940.attribute_43(id);


--
-- Name: movement movement_attribute_44_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_44_ref_fkey FOREIGN KEY (attribute_44_ref) REFERENCES src_a5b3a89d2940.attribute_44(id);


--
-- Name: movement movement_attribute_45_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_45_ref_fkey FOREIGN KEY (attribute_45_ref) REFERENCES src_a5b3a89d2940.attribute_45(id);


--
-- Name: movement movement_attribute_46_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_46_ref_fkey FOREIGN KEY (attribute_46_ref) REFERENCES src_a5b3a89d2940.attribute_46(id);


--
-- Name: movement movement_attribute_47_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_47_ref_fkey FOREIGN KEY (attribute_47_ref) REFERENCES src_a5b3a89d2940.attribute_47(id);


--
-- Name: movement movement_attribute_48_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_48_ref_fkey FOREIGN KEY (attribute_48_ref) REFERENCES src_a5b3a89d2940.attribute_48(id);


--
-- Name: movement movement_attribute_49_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_49_ref_fkey FOREIGN KEY (attribute_49_ref) REFERENCES src_a5b3a89d2940.attribute_49(id);


--
-- Name: movement movement_attribute_4_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_4_ref_fkey FOREIGN KEY (attribute_4_ref) REFERENCES src_a5b3a89d2940.attribute_4(id);


--
-- Name: movement movement_attribute_5_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_5_ref_fkey FOREIGN KEY (attribute_5_ref) REFERENCES src_a5b3a89d2940.attribute_5(id);


--
-- Name: movement movement_attribute_6_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_6_ref_fkey FOREIGN KEY (attribute_6_ref) REFERENCES src_a5b3a89d2940.attribute_6(id);


--
-- Name: movement movement_attribute_7_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_7_ref_fkey FOREIGN KEY (attribute_7_ref) REFERENCES src_a5b3a89d2940.attribute_7(id);


--
-- Name: movement movement_attribute_8_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_8_ref_fkey FOREIGN KEY (attribute_8_ref) REFERENCES src_a5b3a89d2940.attribute_8(id);


--
-- Name: movement movement_attribute_9_ref_fkey; Type: FK CONSTRAINT; Schema: src_a5b3a89d2940; Owner: -
--

ALTER TABLE ONLY src_a5b3a89d2940.movement
    ADD CONSTRAINT movement_attribute_9_ref_fkey FOREIGN KEY (attribute_9_ref) REFERENCES src_a5b3a89d2940.attribute_9(id);


--
-- PostgreSQL database dump complete
--

\unrestrict aoZbAfrJ5agh1hCVZWYm6ZqOCmHwFwHklEpz1skjl0a7ODiKgrsyas5PtHJlbmw


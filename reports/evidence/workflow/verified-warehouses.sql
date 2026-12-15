--
-- PostgreSQL database dump
--

\restrict IGJdpsnLvAx9G63PQFoFg6lzDNHef9xuHgkoSc59IYEJsAGlGWzds5tQeq5xuCy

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
-- Name: dx_release_9b130d0308c2404193242dce0d90c3de; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dx_release_9b130d0308c2404193242dce0d90c3de;


--
-- Name: dx_release_b82484015ae64d7196e413cbe7e1c2b8; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dx_release_b82484015ae64d7196e413cbe7e1c2b8;


--
-- Name: dx_stage_9b130d0308c2404193242dce0d90c3de; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dx_stage_9b130d0308c2404193242dce0d90c3de;


--
-- Name: dx_stage_b82484015ae64d7196e413cbe7e1c2b8; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA dx_stage_b82484015ae64d7196e413cbe7e1c2b8;


--
-- Name: wh_admission_live; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_admission_live;


--
-- Name: wh_atmosphere_exact; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_atmosphere_exact;


--
-- Name: wh_contract_catalog; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_contract_catalog;


--
-- Name: wh_documented_flights; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_documented_flights;


--
-- Name: wh_documented_tips; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_documented_tips;


--
-- Name: wh_domains32; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_domains32;


--
-- Name: wh_nw_aggregates; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_nw_aggregates;


--
-- Name: wh_nw_validated; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_nw_validated;


--
-- Name: wh_payments; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_payments;


--
-- Name: wh_state_rates; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_state_rates;


--
-- Name: wh_xl_validated; Type: SCHEMA; Schema: -; Owner: -
--

CREATE SCHEMA wh_xl_validated;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Dim_VenueHouse; Type: TABLE; Schema: dx_stage_9b130d0308c2404193242dce0d90c3de; Owner: -
--

CREATE TABLE dx_stage_9b130d0308c2404193242dce0d90c3de."Dim_VenueHouse" (
    "House_Code" text NOT NULL,
    "Auditorium" text
);


--
-- Name: Dim_VenueHouse; Type: MATERIALIZED VIEW; Schema: dx_release_9b130d0308c2404193242dce0d90c3de; Owner: -
--

CREATE MATERIALIZED VIEW dx_release_9b130d0308c2404193242dce0d90c3de."Dim_VenueHouse" AS
 SELECT "House_Code",
    "Auditorium"
   FROM dx_stage_9b130d0308c2404193242dce0d90c3de."Dim_VenueHouse"
  WITH NO DATA;


--
-- Name: Fact_TicketAdmission; Type: TABLE; Schema: dx_stage_9b130d0308c2404193242dce0d90c3de; Owner: -
--

CREATE TABLE dx_stage_9b130d0308c2404193242dce0d90c3de."Fact_TicketAdmission" (
    "Ticket_Number" bigint NOT NULL,
    "Site_Code" text,
    "Show_Date" timestamp without time zone,
    "Paid_Amount" numeric(9,2),
    "Currency_Code" character varying(3)
);


--
-- Name: Fact_TicketAdmission; Type: MATERIALIZED VIEW; Schema: dx_release_9b130d0308c2404193242dce0d90c3de; Owner: -
--

CREATE MATERIALIZED VIEW dx_release_9b130d0308c2404193242dce0d90c3de."Fact_TicketAdmission" AS
 SELECT "Ticket_Number",
    "Site_Code",
    "Show_Date",
    "Paid_Amount",
    "Currency_Code"
   FROM dx_stage_9b130d0308c2404193242dce0d90c3de."Fact_TicketAdmission"
  WITH NO DATA;


--
-- Name: Fact_WeatherProbeReading; Type: TABLE; Schema: dx_stage_9b130d0308c2404193242dce0d90c3de; Owner: -
--

CREATE TABLE dx_stage_9b130d0308c2404193242dce0d90c3de."Fact_WeatherProbeReading" (
    "Reading_ID" bigint NOT NULL,
    "Taken_On" timestamp without time zone,
    "Humidity_Percentage" numeric(5,2)
);


--
-- Name: Fact_WeatherProbeReading; Type: MATERIALIZED VIEW; Schema: dx_release_9b130d0308c2404193242dce0d90c3de; Owner: -
--

CREATE MATERIALIZED VIEW dx_release_9b130d0308c2404193242dce0d90c3de."Fact_WeatherProbeReading" AS
 SELECT "Reading_ID",
    "Taken_On",
    "Humidity_Percentage"
   FROM dx_stage_9b130d0308c2404193242dce0d90c3de."Fact_WeatherProbeReading"
  WITH NO DATA;


--
-- Name: Dim_VenueHouse; Type: TABLE; Schema: dx_stage_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

CREATE TABLE dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Dim_VenueHouse" (
    "House_Code" text NOT NULL,
    "Auditorium" text
);


--
-- Name: Dim_VenueHouse; Type: MATERIALIZED VIEW; Schema: dx_release_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

CREATE MATERIALIZED VIEW dx_release_b82484015ae64d7196e413cbe7e1c2b8."Dim_VenueHouse" AS
 SELECT "House_Code",
    "Auditorium"
   FROM dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Dim_VenueHouse"
  WITH NO DATA;


--
-- Name: Fact_TicketAdmission; Type: TABLE; Schema: dx_stage_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

CREATE TABLE dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Fact_TicketAdmission" (
    "Ticket_Number" bigint NOT NULL,
    "Site_Code" text,
    "Show_Date" timestamp without time zone,
    "Paid_Amount" numeric(9,2),
    "Currency_Code" character varying(3)
);


--
-- Name: Fact_TicketAdmission; Type: MATERIALIZED VIEW; Schema: dx_release_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

CREATE MATERIALIZED VIEW dx_release_b82484015ae64d7196e413cbe7e1c2b8."Fact_TicketAdmission" AS
 SELECT "Ticket_Number",
    "Site_Code",
    "Show_Date",
    "Paid_Amount",
    "Currency_Code"
   FROM dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Fact_TicketAdmission"
  WITH NO DATA;


--
-- Name: Fact_WeatherProbeReading; Type: TABLE; Schema: dx_stage_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

CREATE TABLE dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Fact_WeatherProbeReading" (
    "Reading_ID" bigint NOT NULL,
    "Taken_On" timestamp without time zone,
    "Humidity_Percentage" numeric(5,2)
);


--
-- Name: Fact_WeatherProbeReading; Type: MATERIALIZED VIEW; Schema: dx_release_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

CREATE MATERIALIZED VIEW dx_release_b82484015ae64d7196e413cbe7e1c2b8."Fact_WeatherProbeReading" AS
 SELECT "Reading_ID",
    "Taken_On",
    "Humidity_Percentage"
   FROM dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Fact_WeatherProbeReading"
  WITH NO DATA;


--
-- Name: Dim_VenueHouse; Type: VIEW; Schema: wh_admission_live; Owner: -
--

CREATE VIEW wh_admission_live."Dim_VenueHouse" AS
 SELECT "House_Code",
    "Auditorium"
   FROM dx_release_b82484015ae64d7196e413cbe7e1c2b8."Dim_VenueHouse";


--
-- Name: Fact_TicketAdmission; Type: VIEW; Schema: wh_admission_live; Owner: -
--

CREATE VIEW wh_admission_live."Fact_TicketAdmission" AS
 SELECT "Ticket_Number",
    "Site_Code",
    "Show_Date",
    "Paid_Amount",
    "Currency_Code"
   FROM dx_release_b82484015ae64d7196e413cbe7e1c2b8."Fact_TicketAdmission";


--
-- Name: Fact_WeatherProbeReading; Type: VIEW; Schema: wh_admission_live; Owner: -
--

CREATE VIEW wh_admission_live."Fact_WeatherProbeReading" AS
 SELECT "Reading_ID",
    "Taken_On",
    "Humidity_Percentage"
   FROM dx_release_b82484015ae64d7196e413cbe7e1c2b8."Fact_WeatherProbeReading";


--
-- Name: daxora_warehouse_publications_v1; Type: TABLE; Schema: wh_admission_live; Owner: -
--

CREATE TABLE wh_admission_live.daxora_warehouse_publications_v1 (
    publication_id uuid NOT NULL,
    model_id uuid NOT NULL,
    validated_at timestamp with time zone NOT NULL,
    manifest jsonb NOT NULL,
    is_active boolean DEFAULT false NOT NULL
);


--
-- Name: Fact_AtmosphericCO2ConcentrationSeries; Type: TABLE; Schema: wh_atmosphere_exact; Owner: -
--

CREATE TABLE wh_atmosphere_exact."Fact_AtmosphericCO2ConcentrationSeries" (
    "Record_Number" integer,
    "Month_of_Record" numeric(38,11) NOT NULL,
    "Ambient_CO2_Level_ppm" numeric(38,10)
);


--
-- Name: Dim_TariffVersion; Type: TABLE; Schema: wh_contract_catalog; Owner: -
--

CREATE TABLE wh_contract_catalog."Dim_TariffVersion" (
    "Territory" character varying(4) NOT NULL,
    "Fiscal_Year" integer NOT NULL,
    "Band" integer NOT NULL,
    "Revision" integer NOT NULL,
    "Unit_Price" numeric(13,4)
);


--
-- Name: Fact_UsageEvent; Type: TABLE; Schema: wh_contract_catalog; Owner: -
--

CREATE TABLE wh_contract_catalog."Fact_UsageEvent" (
    "Event_Number" integer NOT NULL,
    "Area" character varying(4) NOT NULL,
    "Fiscal_Year" integer NOT NULL,
    "Segment" integer NOT NULL,
    "Edition" integer NOT NULL,
    "Units" integer NOT NULL,
    "Amount" numeric(12,2) NOT NULL
);


--
-- Name: daxora_warehouse_publications_v1; Type: TABLE; Schema: wh_contract_catalog; Owner: -
--

CREATE TABLE wh_contract_catalog.daxora_warehouse_publications_v1 (
    publication_id uuid NOT NULL,
    model_id uuid NOT NULL,
    validated_at timestamp with time zone NOT NULL,
    manifest jsonb NOT NULL
);


--
-- Name: Fact_MonthlyInternationalAirlinePassengers; Type: TABLE; Schema: wh_documented_flights; Owner: -
--

CREATE TABLE wh_documented_flights."Fact_MonthlyInternationalAirlinePassengers" (
    "Year" integer NOT NULL,
    "Month" text NOT NULL,
    "Passengers_thousands" integer
);


--
-- Name: Fact_Tips; Type: TABLE; Schema: wh_documented_tips; Owner: -
--

CREATE TABLE wh_documented_tips."Fact_Tips" (
    "Receipt_Number" integer NOT NULL,
    "Total_Bill_USD" numeric(12,2),
    "Tip_Amount_USD" numeric(12,2),
    "Payer_Sex" text,
    "Smoker_Status" text,
    "Day_of_Week" text,
    "Meal_Time" text,
    "Party_Size" integer
);


--
-- Name: Dim_Adjuster; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Adjuster" (
    "Adjuster_Code" integer NOT NULL,
    "Adjuster_Description" text
);


--
-- Name: Dim_Asset; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Asset" (
    "Asset_Code" integer NOT NULL,
    "Asset_Description" text
);


--
-- Name: Dim_BookingChannel; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_BookingChannel" (
    "Booking_Channel_Code" integer NOT NULL,
    "Booking_Channel_Description" text
);


--
-- Name: Dim_Campus; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Campus" (
    "Campus_Code" integer NOT NULL,
    "Campus_Description" text
);


--
-- Name: Dim_Carrier; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Carrier" (
    "Carrier_Code" integer NOT NULL,
    "Carrier_Description" text
);


--
-- Name: Dim_Commodity; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Commodity" (
    "Commodity_Code" integer NOT NULL,
    "Commodity_Description" text
);


--
-- Name: Dim_Course; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Course" (
    "Course_Code" integer NOT NULL,
    "Course_Description" text
);


--
-- Name: Dim_Department; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Department" (
    "Department_Code" integer NOT NULL,
    "Department_Description" text
);


--
-- Name: Dim_Depot; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Depot" (
    "Depot_Code" integer NOT NULL,
    "Depot_Description" text
);


--
-- Name: Dim_Employee; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Employee" (
    "Employee_Code" integer NOT NULL,
    "Employee_Description" text
);


--
-- Name: Dim_Grade; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Grade" (
    "Grade_Code" integer NOT NULL,
    "Grade_Description" text
);


--
-- Name: Dim_Hotel; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Hotel" (
    "Hotel_Code" integer NOT NULL,
    "Hotel_Description" text
);


--
-- Name: Dim_Network; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Network" (
    "Network_Code" integer NOT NULL,
    "Network_Description" text
);


--
-- Name: Dim_Peril; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Peril" (
    "Peril_Code" integer NOT NULL,
    "Peril_Description" text
);


--
-- Name: Dim_Policy; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Policy" (
    "Policy_Code" integer NOT NULL,
    "Policy_Description" text
);


--
-- Name: Dim_RoomClass; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_RoomClass" (
    "Room_Class_Code" integer NOT NULL,
    "Room_Class_Description" text
);


--
-- Name: Dim_Route; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Route" (
    "Route_Code" integer NOT NULL,
    "Route_Description" text
);


--
-- Name: Dim_Student; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Student" (
    "Student_Code" integer NOT NULL,
    "Student_Description" text
);


--
-- Name: Dim_Subscriber; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Subscriber" (
    "Subscriber_Code" integer NOT NULL,
    "Subscriber_Description" text
);


--
-- Name: Dim_Supplier; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Supplier" (
    "Supplier_Code" integer NOT NULL,
    "Supplier_Description" text
);


--
-- Name: Dim_Tariff; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Tariff" (
    "Tariff_Code" integer NOT NULL,
    "Tariff_Description" text
);


--
-- Name: Dim_Technician; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Technician" (
    "Technician_Code" integer NOT NULL,
    "Technician_Description" text
);


--
-- Name: Dim_Warehouse; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Warehouse" (
    "Warehouse_Code" integer NOT NULL,
    "Warehouse_Description" text
);


--
-- Name: Dim_Workshop; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Dim_Workshop" (
    "Workshop_Code" integer NOT NULL,
    "Workshop_Description" text
);


--
-- Name: Fact_Charge; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Fact_Charge" (
    "Charge_Event_Number" integer NOT NULL,
    "Subscriber_Reference" integer,
    "Network_Reference" integer,
    "Tariff_Reference" integer,
    "Posted_Date" timestamp without time zone,
    "Charge_Amount_USD" numeric(10,2)
);


--
-- Name: Fact_Claim; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Fact_Claim" (
    "Claim_Event_Number" integer NOT NULL,
    "Policy_Reference" integer,
    "Adjuster_Reference" integer,
    "Peril_Reference" integer,
    "Posted_Date" timestamp without time zone,
    "Claim_Amount_USD" numeric(10,2)
);


--
-- Name: Fact_Earning; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Fact_Earning" (
    "Earning_Event_Number" integer NOT NULL,
    "Employee_Reference" integer,
    "Department_Reference" integer,
    "Grade_Reference" integer,
    "Posted_Date" timestamp without time zone,
    "Earning_Amount_USD" numeric(10,2)
);


--
-- Name: Fact_Purchase; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Fact_Purchase" (
    "Purchase_Event_Number" integer NOT NULL,
    "Supplier_Reference" integer,
    "Warehouse_Reference" integer,
    "Commodity_Reference" integer,
    "Posted_Date" timestamp without time zone,
    "Purchase_Amount_USD" numeric(10,2)
);


--
-- Name: Fact_Service; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Fact_Service" (
    "Service_Event_Number" integer NOT NULL,
    "Asset_Reference" integer,
    "Technician_Reference" integer,
    "Workshop_Reference" integer,
    "Posted_Date" timestamp without time zone,
    "Service_Amount_USD" numeric(10,2)
);


--
-- Name: Fact_Shipment; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Fact_Shipment" (
    "Shipment_Event_Number" integer NOT NULL,
    "Carrier_Reference" integer,
    "Depot_Reference" integer,
    "Route_Reference" integer,
    "Posted_Date" timestamp without time zone,
    "Shipment_Amount_USD" numeric(10,2)
);


--
-- Name: Fact_Stay; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Fact_Stay" (
    "Stay_Event_Number" integer NOT NULL,
    "Hotel_Reference" integer,
    "Room_Class_Reference" integer,
    "Booking_Channel_Reference" integer,
    "Posted_Date" timestamp without time zone,
    "Stay_Amount_USD" numeric(10,2)
);


--
-- Name: Fact_Tuition; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32."Fact_Tuition" (
    "Tuition_Event_Number" integer NOT NULL,
    "Student_Reference" integer,
    "Course_Reference" integer,
    "Campus_Reference" integer,
    "Posted_Date" timestamp without time zone,
    "Tuition_Amount_USD" numeric(10,2)
);


--
-- Name: daxora_warehouse_publications_v1; Type: TABLE; Schema: wh_domains32; Owner: -
--

CREATE TABLE wh_domains32.daxora_warehouse_publications_v1 (
    publication_id uuid NOT NULL,
    model_id uuid NOT NULL,
    validated_at timestamp with time zone NOT NULL,
    manifest jsonb NOT NULL
);


--
-- Name: Agg_OrderLines; Type: TABLE; Schema: wh_nw_aggregates; Owner: -
--

CREATE TABLE wh_nw_aggregates."Agg_OrderLines" (
    "Order_ID" integer NOT NULL,
    "Product_ID" integer NOT NULL,
    "Sum_Quantity" bigint,
    "Row_Count" bigint NOT NULL
);


--
-- Name: Agg_OrdersMonthly; Type: TABLE; Schema: wh_nw_aggregates; Owner: -
--

CREATE TABLE wh_nw_aggregates."Agg_OrdersMonthly" (
    "Customer_ID" text,
    "Month" date,
    "Row_Count" bigint NOT NULL
);


--
-- Name: Dim_Customers; Type: TABLE; Schema: wh_nw_aggregates; Owner: -
--

CREATE TABLE wh_nw_aggregates."Dim_Customers" (
    "Customer_ID" text NOT NULL,
    "Company_Name" text,
    "Country" text
);


--
-- Name: Dim_ProductCategories; Type: TABLE; Schema: wh_nw_aggregates; Owner: -
--

CREATE TABLE wh_nw_aggregates."Dim_ProductCategories" (
    "Category_ID" integer NOT NULL,
    "Category_Name" text
);


--
-- Name: Dim_Products; Type: TABLE; Schema: wh_nw_aggregates; Owner: -
--

CREATE TABLE wh_nw_aggregates."Dim_Products" (
    "Product_ID" integer NOT NULL,
    "Product_Name" text,
    "Category_ID" integer,
    "List_Unit_Price" numeric(38,10)
);


--
-- Name: Fact_OrderLines; Type: TABLE; Schema: wh_nw_aggregates; Owner: -
--

CREATE TABLE wh_nw_aggregates."Fact_OrderLines" (
    "Order_ID" integer NOT NULL,
    "Product_ID" integer NOT NULL,
    "Unit_Price" numeric(38,10),
    "Quantity" integer,
    "Discount_Rate" numeric(38,10)
);


--
-- Name: Fact_Orders; Type: TABLE; Schema: wh_nw_aggregates; Owner: -
--

CREATE TABLE wh_nw_aggregates."Fact_Orders" (
    "Order_ID" integer NOT NULL,
    "Customer_ID" text,
    "Order_Date" timestamp without time zone,
    "Freight_Charge" numeric(38,10)
);


--
-- Name: daxora_warehouse_publications_v1; Type: TABLE; Schema: wh_nw_aggregates; Owner: -
--

CREATE TABLE wh_nw_aggregates.daxora_warehouse_publications_v1 (
    publication_id uuid NOT NULL,
    model_id uuid NOT NULL,
    validated_at timestamp with time zone NOT NULL,
    manifest jsonb NOT NULL
);


--
-- Name: Dim_Customers; Type: TABLE; Schema: wh_nw_validated; Owner: -
--

CREATE TABLE wh_nw_validated."Dim_Customers" (
    "Customer_ID" text NOT NULL,
    "Company_Name" text,
    "Country" text
);


--
-- Name: Dim_ProductCategories; Type: TABLE; Schema: wh_nw_validated; Owner: -
--

CREATE TABLE wh_nw_validated."Dim_ProductCategories" (
    "Category_ID" integer NOT NULL,
    "Category_Name" text
);


--
-- Name: Dim_Products; Type: TABLE; Schema: wh_nw_validated; Owner: -
--

CREATE TABLE wh_nw_validated."Dim_Products" (
    "Product_ID" integer NOT NULL,
    "Product_Name" text,
    "Category_ID" integer,
    "Unit_Price" numeric(38,10)
);


--
-- Name: Fact_OrderLines; Type: TABLE; Schema: wh_nw_validated; Owner: -
--

CREATE TABLE wh_nw_validated."Fact_OrderLines" (
    "Order_ID" integer NOT NULL,
    "Product_ID" integer NOT NULL,
    "Unit_Price" numeric(38,10),
    "Quantity" integer,
    "Discount" numeric(38,10)
);


--
-- Name: Fact_Orders; Type: TABLE; Schema: wh_nw_validated; Owner: -
--

CREATE TABLE wh_nw_validated."Fact_Orders" (
    "Order_ID" integer NOT NULL,
    "Customer_ID" text,
    "Order_Date" timestamp without time zone,
    "Freight" numeric(38,10)
);


--
-- Name: Fact_PaymentEvents; Type: TABLE; Schema: wh_payments; Owner: -
--

CREATE TABLE wh_payments."Fact_PaymentEvents" (
    "Event_ID" integer NOT NULL,
    "Payment_Amount" numeric(12,2),
    "Business_Day" timestamp without time zone,
    "Update_Sequence" bigint,
    "Label" text,
    CONSTRAINT fixture_amount CHECK (("Payment_Amount" <> 654.32))
);


--
-- Name: Fact_StateArrestStatistics1973; Type: TABLE; Schema: wh_state_rates; Owner: -
--

CREATE TABLE wh_state_rates."Fact_StateArrestStatistics1973" (
    "State" text NOT NULL,
    "Murder_Arrests_per_100k" numeric(6,1),
    "Assault_Arrests_per_100k" integer,
    "Urban_Population_Share" integer,
    "Rape_Arrests_per_100k" numeric(6,1)
);


--
-- Name: Bridge_EmployeeTerritoryAssignments; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Bridge_EmployeeTerritoryAssignments" (
    "Employee_ID" integer NOT NULL,
    "Territory_ID" text NOT NULL
);


--
-- Name: Dim_Categories; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Dim_Categories" (
    "Category_ID" integer NOT NULL,
    "Category_Name" text
);


--
-- Name: Dim_Customers; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Dim_Customers" (
    "Customer_ID" text NOT NULL,
    "Company_Name" text,
    "Country" text
);


--
-- Name: Dim_Employees; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Dim_Employees" (
    "Employee_ID" integer NOT NULL,
    "Title" text,
    "Region" text
);


--
-- Name: Dim_Products; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Dim_Products" (
    "Product_ID" integer NOT NULL,
    "Product_Name" text,
    "Category_ID" integer,
    "List_Unit_Price" numeric(38,10),
    "Supplier_ID" integer
);


--
-- Name: Dim_Regions; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Dim_Regions" (
    "Region_ID" integer NOT NULL,
    "Region_Name" text
);


--
-- Name: Dim_Shippers; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Dim_Shippers" (
    "Shipper_ID" integer NOT NULL,
    "Company_Name" text
);


--
-- Name: Dim_Suppliers; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Dim_Suppliers" (
    "Supplier_ID" integer NOT NULL,
    "Company_Name" text,
    "Country" text
);


--
-- Name: Dim_Territories; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Dim_Territories" (
    "Territory_ID" text NOT NULL,
    "Territory_Name" text,
    "Region_ID" integer
);


--
-- Name: Fact_OrderLines; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Fact_OrderLines" (
    "Order_ID" integer NOT NULL,
    "Product_ID" integer NOT NULL,
    "Unit_Price" numeric(38,10),
    "Quantity" integer,
    "Discount" numeric(38,10)
);


--
-- Name: Fact_Orders; Type: TABLE; Schema: wh_xl_validated; Owner: -
--

CREATE TABLE wh_xl_validated."Fact_Orders" (
    "Order_ID" integer NOT NULL,
    "Customer_ID" text,
    "Order_Date" timestamp without time zone,
    "Freight" numeric(38,10),
    "Shipper_ID" integer,
    "Employee_ID" integer
);


--
-- Data for Name: Dim_VenueHouse; Type: TABLE DATA; Schema: dx_stage_9b130d0308c2404193242dce0d90c3de; Owner: -
--

COPY dx_stage_9b130d0308c2404193242dce0d90c3de."Dim_VenueHouse" ("House_Code", "Auditorium") FROM stdin;
E	East Hall
W	West Hall
\.


--
-- Data for Name: Fact_TicketAdmission; Type: TABLE DATA; Schema: dx_stage_9b130d0308c2404193242dce0d90c3de; Owner: -
--

COPY dx_stage_9b130d0308c2404193242dce0d90c3de."Fact_TicketAdmission" ("Ticket_Number", "Site_Code", "Show_Date", "Paid_Amount", "Currency_Code") FROM stdin;
101	E	2026-04-10 00:00:00	25.00	USD
102	E	2026-04-10 00:00:00	25.00	USD
103	E	2026-04-11 00:00:00	-10.00	USD
104	W	2026-04-10 00:00:00	30.00	EUR
\.


--
-- Data for Name: Fact_WeatherProbeReading; Type: TABLE DATA; Schema: dx_stage_9b130d0308c2404193242dce0d90c3de; Owner: -
--

COPY dx_stage_9b130d0308c2404193242dce0d90c3de."Fact_WeatherProbeReading" ("Reading_ID", "Taken_On", "Humidity_Percentage") FROM stdin;
101	2026-04-10 00:00:00	52.00
102	2026-04-10 00:00:00	53.50
103	2026-04-11 00:00:00	51.25
104	2026-04-12 00:00:00	65.25
\.


--
-- Data for Name: Dim_VenueHouse; Type: TABLE DATA; Schema: dx_stage_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

COPY dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Dim_VenueHouse" ("House_Code", "Auditorium") FROM stdin;
E	East Hall
W	West Hall
\.


--
-- Data for Name: Fact_TicketAdmission; Type: TABLE DATA; Schema: dx_stage_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

COPY dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Fact_TicketAdmission" ("Ticket_Number", "Site_Code", "Show_Date", "Paid_Amount", "Currency_Code") FROM stdin;
101	E	2026-04-10 00:00:00	25.00	USD
102	E	2026-04-10 00:00:00	25.00	USD
103	E	2026-04-11 00:00:00	-10.00	USD
104	W	2026-04-10 00:00:00	30.00	EUR
\.


--
-- Data for Name: Fact_WeatherProbeReading; Type: TABLE DATA; Schema: dx_stage_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

COPY dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Fact_WeatherProbeReading" ("Reading_ID", "Taken_On", "Humidity_Percentage") FROM stdin;
101	2026-04-10 00:00:00	52.00
102	2026-04-10 00:00:00	53.50
103	2026-04-11 00:00:00	51.25
104	2026-04-12 00:00:00	65.25
\.


--
-- Data for Name: daxora_warehouse_publications_v1; Type: TABLE DATA; Schema: wh_admission_live; Owner: -
--

COPY wh_admission_live.daxora_warehouse_publications_v1 (publication_id, model_id, validated_at, manifest, is_active) FROM stdin;
9b130d03-08c2-4041-9324-2dce0d90c3de	9869310e-0594-4a61-a9c3-156738e7d5d6	2026-12-15 20:27:00.050646+04	{"tables": [{"runId": "6e442ddc-6c3c-b9ef-56e6-585e95d327d6", "loadMode": "Full", "rowsRead": 2, "semantics": {"role": "Dimension", "grain": "one row per house_code", "modelId": "9869310e-0594-4a61-a9c3-156738e7d5d6", "catalogNote": null, "description": "Venue houses with auditorium names, keyed by house_code.", "factPattern": null, "businessName": "Venue House", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "house_code", "aggregation": "CountDistinct", "description": "House Code is a String(max) identifier from public.holdout_venue.house_code.", "businessName": "House Code", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Identifier", "sourceName": "auditorium", "aggregation": "CountDistinct", "description": "Auditorium is a String(max) identifier from public.holdout_venue.auditorium.", "businessName": "Auditorium", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["house_code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Count distinct house_code or auditorium; no numeric measures to aggregate.", "preparation": "No deduplication needed (0% duplicate rows). house_code is the primary key; auditorium is a descriptive attribute.", "refreshReason": "No unambiguous change marker was measured; full read is safe for this small table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "2bd34580-dac8-4230-9e6f-81a61446b376", "reconciled": true, "completedAt": "2026-12-15T16:26:01.5775752+00:00", "rowsWritten": 2, "qualityScore": null, "rowsRejected": 0, "sourceObject": "public.holdout_venue", "outputColumns": [{"name": "House_Code", "sources": ["source.house_code"], "nullable": false, "operations": ["rename house_code -> House_Code", "convert text -> String(max)"], "canonicalType": "String(max)"}, {"name": "Auditorium", "sources": ["source.auditorium"], "nullable": true, "operations": ["rename auditorium -> Auditorium", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "d6095a773f125349a2dc58542d4aa1629d6acbd8eb1956287152906e57e2566b", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "quarantinedRows": 0, "watermarkColumn": null, "destinationTable": "Dim_VenueHouse", "executionSeconds": 0.2692492, "agentPeakMemoryMb": 261, "destinationSchema": "wh_admission_live", "destinationCatalog": null}, {"runId": "2b0d020a-8dd6-bad0-965f-bcbd25956143", "loadMode": "Full", "rowsRead": 4, "semantics": {"role": "Fact", "grain": "one row per reading_id", "modelId": "9869310e-0594-4a61-a9c3-156738e7d5d6", "catalogNote": null, "description": "Independent weather station humidity observations; one observation per reading identifier.", "factPattern": null, "businessName": "Weather Probe Reading", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "reading_id", "aggregation": "CountDistinct", "description": "Reading Id is a Int64 identifier from public.holdout_probe.reading_id.", "businessName": "Reading ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "taken_on", "aggregation": "None", "description": "Taken On is a DateTime temporal attribute of Holdout Probe.", "businessName": "Taken On", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "humidity_pct", "aggregation": "None", "description": "Humidity Pct is a numeric measure at the grain of Holdout Probe.", "businessName": "Humidity Percentage", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["reading_id"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Avg humidity_pct across all rows is valid; Sum is not meaningful.", "preparation": "No deduplication needed (0% duplicate rows). humidity_pct is a measure; taken_on is a date.", "refreshReason": "No unambiguous change marker was measured; full read is safe for this small table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "c2a9826f-3ddf-4747-905c-a6061a33da16", "reconciled": true, "completedAt": "2026-12-15T16:26:19.8081162+00:00", "rowsWritten": 4, "qualityScore": null, "rowsRejected": 0, "sourceObject": "public.holdout_probe", "outputColumns": [{"name": "Reading_ID", "sources": ["source.reading_id"], "nullable": false, "operations": ["rename reading_id -> Reading_ID", "convert bigint -> Int64", "trim"], "canonicalType": "Int64"}, {"name": "Taken_On", "sources": ["source.taken_on"], "nullable": true, "operations": ["rename taken_on -> Taken_On", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Humidity_Percentage", "sources": ["source.humidity_pct"], "nullable": true, "operations": ["rename humidity_pct -> Humidity_Percentage", "convert numeric -> Decimal(5,2)", "trim"], "canonicalType": "Decimal(5,2)"}], "packageSha256": "ebaf72acc811ec6afc77b0393617eb1b519cd6524439d5aeb1bba6d274b55816", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "quarantinedRows": 0, "watermarkColumn": null, "destinationTable": "Fact_WeatherProbeReading", "executionSeconds": 0.0719032, "agentPeakMemoryMb": 256, "destinationSchema": "wh_admission_live", "destinationCatalog": null}, {"runId": "c77d69fa-f98a-cadc-b80c-66f6730ad13f", "loadMode": "Full", "rowsRead": 4, "semantics": {"role": "Fact", "grain": "one row per ticket_no", "modelId": "9869310e-0594-4a61-a9c3-156738e7d5d6", "catalogNote": null, "description": "Ticket settlement events with signed paid amount in currency_code, site code, and show date.", "factPattern": null, "businessName": "Ticket Admission", "orphanPolicy": 0, "relationships": [{"members": [{"source": "site", "target": "house_code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 4, "targetSource": "public.holdout_venue", "matchedDistinct": 2, "publishedTarget": "wh_admission_live.Dim_VenueHouse", "comparedDistinct": 2, "completeEvidence": true, "destinationMembers": [{"source": "Site_Code", "target": "House_Code"}], "publishedTargetKey": "House_Code", "publishedForeignKey": "Site_Code", "destinationConstraintName": null, "destinationConstraintState": "Validated logical relationship"}], "sourceColumns": [{"role": "Identifier", "sourceName": "ticket_no", "aggregation": "CountDistinct", "description": "Ticket No is a Int64 identifier from public.holdout_admission.ticket_no.", "businessName": "Ticket Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "site", "aggregation": "None", "description": "Site is a candidate reference on Holdout Admission. Use the approved relationship for its target and cardinality.", "businessName": "Site Code", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "show_date", "aggregation": "None", "description": "Show Date is a DateTime temporal attribute of Holdout Admission.", "businessName": "Show Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "paid", "aggregation": "None", "description": "Signed ticket settlement amount, denominated in currency_code. Refunds are negative.", "businessName": "Paid Amount", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Catalog", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Identifier", "sourceName": "currency_code", "aggregation": "CountDistinct", "description": "Currency Code qualifies measures on Holdout Admission. Group measures by this Currency unless an approved conversion is available.", "businessName": "Currency Code", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": "Currency", "observedPaddedRows": 0}], "profileFindings": [{"kind": "Repeated identifier", "count": 2, "countUnit": "excess non-null occurrences", "profiledRows": 4, "sourceColumns": ["currency_code"], "completeProfile": true, "recommendedAction": "Check transaction grain, composite keys and history before treating repeated identifiers as errors."}], "declaredSourceKey": ["ticket_no"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum paid only after filtering to a single currency_code and appropriate date range; otherwise use None.", "preparation": "No deduplication needed (0% duplicate rows). Preserve negative paid amounts as refunds. Keep currency_code for denomination.", "refreshReason": "No unambiguous change marker was measured; full read is safe for this small table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "246caebd-98dc-4863-9371-592c63214c9b", "reconciled": true, "completedAt": "2026-12-15T16:26:40.0608937+00:00", "rowsWritten": 4, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "public.holdout_admission", "outputColumns": [{"name": "Ticket_Number", "sources": ["source.ticket_no"], "nullable": false, "operations": ["rename ticket_no -> Ticket_Number", "convert bigint -> Int64", "trim"], "canonicalType": "Int64"}, {"name": "Site_Code", "sources": ["source.site"], "nullable": true, "operations": ["rename site -> Site_Code", "convert text -> String(max)"], "canonicalType": "String(max)"}, {"name": "Show_Date", "sources": ["source.show_date"], "nullable": true, "operations": ["rename show_date -> Show_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Paid_Amount", "sources": ["source.paid"], "nullable": true, "operations": ["rename paid -> Paid_Amount", "convert numeric -> Decimal(9,2)", "trim"], "canonicalType": "Decimal(9,2)"}, {"name": "Currency_Code", "sources": ["source.currency_code"], "nullable": true, "operations": ["rename currency_code -> Currency_Code", "convert character -> String(3)"], "canonicalType": "String(3)"}], "packageSha256": "d4c8765bf626eedd3dc9c931da463f04520cb16d6dd85e01c77190e12502809b", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Venue House", "failed": 0, "passed": true, "checked": 4, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "quarantinedRows": 0, "watermarkColumn": null, "destinationTable": "Fact_TicketAdmission", "executionSeconds": 0.1041044, "agentPeakMemoryMb": 251, "destinationSchema": "wh_admission_live", "destinationCatalog": null}], "modelId": "9869310e-0594-4a61-a9c3-156738e7d5d6", "executionId": "9b130d03-08c2-4041-9324-2dce0d90c3de", "validatedAt": "2026-12-15T16:27:00.050646+00:00", "publicationId": "9b130d03-08c2-4041-9324-2dce0d90c3de", "contractVersion": 1, "referenceChecks": [{"source": "wh_admission_live.Fact_TicketAdmission", "target": "wh_admission_live.Dim_VenueHouse", "members": [{"source": "Site_Code", "target": "House_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 2, "comparedRows": 4, "distinctKeys": 2}]}	f
b8248401-5ae6-4d71-96e4-13cbe7e1c2b8	9869310e-0594-4a61-a9c3-156738e7d5d6	2026-12-15 20:47:02.009141+04	{"tables": [{"runId": "5a97fe5d-ee8c-8a88-51ad-76ba7e9c5884", "loadMode": "Full", "rowsRead": 2, "semantics": {"role": "Dimension", "grain": "one row per house_code", "modelId": "9869310e-0594-4a61-a9c3-156738e7d5d6", "catalogNote": null, "description": "Venue houses with auditorium names, keyed by house_code.", "factPattern": null, "businessName": "Venue House", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "dateRole": null, "sourceName": "house_code", "aggregation": "CountDistinct", "description": "House Code is a String(max) identifier from public.holdout_venue.house_code.", "businessName": "House Code", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": []}, {"role": "Identifier", "dateRole": null, "sourceName": "auditorium", "aggregation": "CountDistinct", "description": "Auditorium is a String(max) identifier from public.holdout_venue.auditorium.", "businessName": "Auditorium", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": []}], "profileFindings": [], "declaredSourceKey": ["house_code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Count distinct house_code or auditorium; no numeric measures to aggregate.", "preparation": "No deduplication needed (0% duplicate rows). house_code is the primary key; auditorium is a descriptive attribute.", "refreshReason": "No unambiguous change marker was measured; full read is safe for this small table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "ec727cfa-4ae0-440a-98c9-0cd3fae9a3e7", "reconciled": true, "completedAt": "2026-12-15T16:46:06.9891201+00:00", "rowsWritten": 2, "qualityScore": null, "rowsRejected": 0, "sourceObject": "public.holdout_venue", "outputColumns": [{"name": "House_Code", "sources": ["source.house_code"], "nullable": false, "operations": ["rename house_code -> House_Code", "convert text -> String(max)"], "canonicalType": "String(max)"}, {"name": "Auditorium", "sources": ["source.auditorium"], "nullable": true, "operations": ["rename auditorium -> Auditorium", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "1e00051d5654627af77894d7f41cdef6b5fe7fed36a78b4abea2332f6f2dc8c5", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "quarantinedRows": 0, "watermarkColumn": null, "destinationTable": "Dim_VenueHouse", "executionSeconds": 0.3133772, "agentPeakMemoryMb": 255, "destinationSchema": "wh_admission_live", "destinationCatalog": {"columns": [{"name": "House_Code", "type": "text", "scale": 0, "nullable": false, "maxLength": -1, "precision": 0, "description": null}, {"name": "Auditorium", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "f86a073a-7f3a-77b5-16dc-449cfe36829e", "loadMode": "Full", "rowsRead": 4, "semantics": {"role": "Fact", "grain": "one row per reading_id", "modelId": "9869310e-0594-4a61-a9c3-156738e7d5d6", "catalogNote": null, "description": "Independent weather station humidity observations; one observation per reading identifier.", "factPattern": null, "businessName": "Weather Probe Reading", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "dateRole": null, "sourceName": "reading_id", "aggregation": "CountDistinct", "description": "Reading Id is a Int64 identifier from public.holdout_probe.reading_id.", "businessName": "Reading ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": []}, {"role": "Date", "dateRole": "CalendarDate", "sourceName": "taken_on", "aggregation": "None", "description": "Taken On is a DateTime temporal attribute of Holdout Probe.", "businessName": "Taken On", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": []}, {"role": "Measure", "dateRole": null, "sourceName": "humidity_pct", "aggregation": "None", "description": "Humidity Pct is a numeric measure at the grain of Holdout Probe.", "businessName": "Humidity Percentage", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": []}], "profileFindings": [], "declaredSourceKey": ["reading_id"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Avg humidity_pct across all rows is valid; Sum is not meaningful.", "preparation": "No deduplication needed (0% duplicate rows). humidity_pct is a measure; taken_on is a date.", "refreshReason": "No unambiguous change marker was measured; full read is safe for this small table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "2f7c49a3-7aeb-465f-9285-c24e76b7b438", "reconciled": true, "completedAt": "2026-12-15T16:46:21.2466564+00:00", "rowsWritten": 4, "qualityScore": null, "rowsRejected": 0, "sourceObject": "public.holdout_probe", "outputColumns": [{"name": "Reading_ID", "sources": ["source.reading_id"], "nullable": false, "operations": ["rename reading_id -> Reading_ID", "convert bigint -> Int64", "trim"], "canonicalType": "Int64"}, {"name": "Taken_On", "sources": ["source.taken_on"], "nullable": true, "operations": ["rename taken_on -> Taken_On", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Humidity_Percentage", "sources": ["source.humidity_pct"], "nullable": true, "operations": ["rename humidity_pct -> Humidity_Percentage", "convert numeric -> Decimal(5,2)", "trim"], "canonicalType": "Decimal(5,2)"}], "packageSha256": "5105710d555d1b0fd050aa8f2a0827c121cecb77a2d17058860a6c9f3cd246b7", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "quarantinedRows": 0, "watermarkColumn": null, "destinationTable": "Fact_WeatherProbeReading", "executionSeconds": 0.0872279, "agentPeakMemoryMb": 253, "destinationSchema": "wh_admission_live", "destinationCatalog": {"columns": [{"name": "Reading_ID", "type": "bigint", "scale": 0, "nullable": false, "maxLength": -1, "precision": 64, "description": null}, {"name": "Taken_On", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Humidity_Percentage", "type": "numeric(5,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 5, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "d9d61418-4fef-fde8-863f-6a4b5eda83c4", "loadMode": "Full", "rowsRead": 4, "semantics": {"role": "Fact", "grain": "one row per ticket_no", "modelId": "9869310e-0594-4a61-a9c3-156738e7d5d6", "catalogNote": null, "description": "Ticket settlement events with signed paid amount in currency_code, site code, and show date.", "factPattern": null, "businessName": "Ticket Admission", "orphanPolicy": 0, "relationships": [{"members": [{"source": "site", "target": "house_code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 4, "targetSource": "public.holdout_venue", "matchedDistinct": 2, "publishedTarget": "wh_admission_live.Dim_VenueHouse", "comparedDistinct": 2, "completeEvidence": true, "destinationMembers": [{"source": "Site_Code", "target": "House_Code"}], "publishedTargetKey": "House_Code", "publishedForeignKey": "Site_Code", "destinationConstraintName": null, "destinationConstraintState": "Validated logical relationship"}], "sourceColumns": [{"role": "Identifier", "dateRole": null, "sourceName": "ticket_no", "aggregation": "CountDistinct", "description": "Ticket No is a Int64 identifier from public.holdout_admission.ticket_no.", "businessName": "Ticket Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": []}, {"role": "ForeignKey", "dateRole": null, "sourceName": "site", "aggregation": "None", "description": "Site is a candidate reference on Holdout Admission. Use the approved relationship for its target and cardinality.", "businessName": "Site Code", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": []}, {"role": "Date", "dateRole": "CalendarDate", "sourceName": "show_date", "aggregation": "None", "description": "Show Date is a DateTime temporal attribute of Holdout Admission.", "businessName": "Show Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": []}, {"role": "Measure", "dateRole": null, "sourceName": "paid", "aggregation": "None", "description": "Signed ticket settlement amount, denominated in currency_code. Refunds are negative.", "businessName": "Paid Amount", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Catalog", "measurementContext": null, "observedPaddedRows": 0, "aggregationContextSources": ["currency_code"]}, {"role": "Identifier", "dateRole": null, "sourceName": "currency_code", "aggregation": "CountDistinct", "description": "Currency Code qualifies measures on Holdout Admission. Group measures by this Currency unless an approved conversion is available.", "businessName": "Currency Code", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": "Currency", "observedPaddedRows": 0, "aggregationContextSources": []}], "profileFindings": [{"kind": "Repeated identifier", "count": 2, "countUnit": "excess non-null occurrences", "profiledRows": 4, "sourceColumns": ["currency_code"], "completeProfile": true, "recommendedAction": "Check transaction grain, composite keys and history before treating repeated identifiers as errors."}], "declaredSourceKey": ["ticket_no"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum paid only after filtering to a single currency_code and appropriate date range; otherwise use None.", "preparation": "No deduplication needed (0% duplicate rows). Preserve negative paid amounts as refunds. Keep currency_code for denomination.", "refreshReason": "No unambiguous change marker was measured; full read is safe for this small table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "c86a1909-3da7-4b1f-8042-4b5424eb1600", "reconciled": true, "completedAt": "2026-12-15T16:46:41.6865151+00:00", "rowsWritten": 4, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "public.holdout_admission", "outputColumns": [{"name": "Ticket_Number", "sources": ["source.ticket_no"], "nullable": false, "operations": ["rename ticket_no -> Ticket_Number", "convert bigint -> Int64", "trim"], "canonicalType": "Int64"}, {"name": "Site_Code", "sources": ["source.site"], "nullable": true, "operations": ["rename site -> Site_Code", "convert text -> String(max)"], "canonicalType": "String(max)"}, {"name": "Show_Date", "sources": ["source.show_date"], "nullable": true, "operations": ["rename show_date -> Show_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Paid_Amount", "sources": ["source.paid"], "nullable": true, "operations": ["rename paid -> Paid_Amount", "convert numeric -> Decimal(9,2)", "trim"], "canonicalType": "Decimal(9,2)"}, {"name": "Currency_Code", "sources": ["source.currency_code"], "nullable": true, "operations": ["rename currency_code -> Currency_Code", "convert character -> String(3)"], "canonicalType": "String(3)"}], "packageSha256": "8463acc9990c96016125a80378ededda8d9ce93d86ffd482be790ef3c7003ae2", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Venue House", "failed": 0, "passed": true, "checked": 4, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "quarantinedRows": 0, "watermarkColumn": null, "destinationTable": "Fact_TicketAdmission", "executionSeconds": 0.1357617, "agentPeakMemoryMb": 255, "destinationSchema": "wh_admission_live", "destinationCatalog": {"columns": [{"name": "Ticket_Number", "type": "bigint", "scale": 0, "nullable": false, "maxLength": -1, "precision": 64, "description": null}, {"name": "Site_Code", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Show_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Paid_Amount", "type": "numeric(9,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 9, "description": null}, {"name": "Currency_Code", "type": "character varying(3)", "scale": 0, "nullable": true, "maxLength": 3, "precision": 0, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}], "modelId": "9869310e-0594-4a61-a9c3-156738e7d5d6", "executionId": "b8248401-5ae6-4d71-96e4-13cbe7e1c2b8", "requestedAt": "2026-12-15T16:46:01.3756497+00:00", "validatedAt": "2026-12-15T16:47:02.0091414+00:00", "publicationId": "b8248401-5ae6-4d71-96e4-13cbe7e1c2b8", "releaseSchema": "dx_release_b82484015ae64d7196e413cbe7e1c2b8", "contractVersion": 1, "referenceChecks": [{"source": "wh_admission_live.Fact_TicketAdmission", "target": "wh_admission_live.Dim_VenueHouse", "members": [{"source": "Site_Code", "target": "House_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 2, "comparedRows": 4, "distinctKeys": 2}], "previousPublicationId": "9b130d03-08c2-4041-9324-2dce0d90c3de"}	t
\.


--
-- Data for Name: Fact_AtmosphericCO2ConcentrationSeries; Type: TABLE DATA; Schema: wh_atmosphere_exact; Owner: -
--

COPY wh_atmosphere_exact."Fact_AtmosphericCO2ConcentrationSeries" ("Record_Number", "Month_of_Record", "Ambient_CO2_Level_ppm") FROM stdin;
1	1959.00000000000	315.4200000000
2	1959.08333333334	316.3100000000
3	1959.16666666668	316.5000000000
4	1959.25000000002	317.5600000000
5	1959.33333333336	318.1300000000
6	1959.41666666670	318.0000000000
7	1959.50000000004	316.3900000000
8	1959.58333333338	314.6500000000
9	1959.66666666672	313.6800000000
10	1959.75000000006	313.1800000000
11	1959.83333333340	314.6600000000
12	1959.91666666675	315.4300000000
13	1960.00000000000	316.2700000000
14	1960.08333333343	316.8100000000
15	1960.16666666677	317.4200000000
16	1960.25000000011	318.8700000000
17	1960.33333333345	319.8700000000
18	1960.41666666679	319.4300000000
19	1960.50000000013	318.0100000000
20	1960.58333333347	315.7400000000
21	1960.66666666681	314.0000000000
22	1960.75000000015	313.6800000000
23	1960.83333333349	314.8400000000
24	1960.91666666683	316.0300000000
25	1961.00000000000	316.7300000000
26	1961.08333333351	317.5400000000
27	1961.16666666685	318.3800000000
28	1961.25000000019	319.3100000000
29	1961.33333333353	320.4200000000
30	1961.41666666687	319.6100000000
31	1961.50000000021	318.4200000000
32	1961.58333333355	316.6300000000
33	1961.66666666690	314.8300000000
34	1961.75000000024	315.1600000000
35	1961.83333333358	315.9400000000
36	1961.91666666692	316.8500000000
37	1962.00000000000	317.7800000000
38	1962.08333333360	318.4000000000
39	1962.16666666694	319.5300000000
40	1962.25000000028	320.4200000000
41	1962.33333333362	320.8500000000
42	1962.41666666696	320.4500000000
43	1962.50000000030	319.4500000000
44	1962.58333333364	317.2500000000
45	1962.66666666698	316.1100000000
46	1962.75000000032	315.2700000000
47	1962.83333333366	316.5300000000
48	1962.91666666700	317.5300000000
49	1963.00000000000	318.5800000000
50	1963.08333333368	318.9200000000
51	1963.16666666702	319.7000000000
52	1963.25000000036	321.2200000000
53	1963.33333333370	322.0800000000
54	1963.41666666704	321.3100000000
55	1963.50000000039	319.5800000000
56	1963.58333333373	317.6100000000
57	1963.66666666707	316.0500000000
58	1963.75000000041	315.8300000000
59	1963.83333333375	316.9100000000
60	1963.91666666709	318.2000000000
61	1964.00000000000	319.4100000000
62	1964.08333333377	320.0700000000
63	1964.16666666711	320.7400000000
64	1964.25000000045	321.4000000000
65	1964.33333333379	322.0600000000
66	1964.41666666713	321.7300000000
67	1964.50000000047	320.2700000000
68	1964.58333333381	318.5400000000
69	1964.66666666715	316.5400000000
70	1964.75000000049	316.7100000000
71	1964.83333333383	317.5300000000
72	1964.91666666717	318.5500000000
73	1965.00000000000	319.2700000000
74	1965.08333333385	320.2800000000
75	1965.16666666720	320.7300000000
76	1965.25000000054	321.9700000000
77	1965.33333333388	322.0000000000
78	1965.41666666722	321.7100000000
79	1965.50000000056	321.0500000000
80	1965.58333333390	318.7100000000
81	1965.66666666724	317.6600000000
82	1965.75000000058	317.1400000000
83	1965.83333333392	318.7000000000
84	1965.91666666726	319.2500000000
85	1966.00000000000	320.4600000000
86	1966.08333333394	321.4300000000
87	1966.16666666728	322.2300000000
88	1966.25000000062	323.5400000000
89	1966.33333333396	323.9100000000
90	1966.41666666730	323.5900000000
91	1966.50000000064	322.2400000000
92	1966.58333333398	320.2000000000
93	1966.66666666732	318.4800000000
94	1966.75000000066	317.9400000000
95	1966.83333333400	319.6300000000
96	1966.91666666734	320.8700000000
97	1967.00000000000	322.1700000000
98	1967.08333333403	322.3400000000
99	1967.16666666737	322.8800000000
100	1967.25000000071	324.2500000000
101	1967.33333333405	324.8300000000
102	1967.41666666739	323.9300000000
103	1967.50000000073	322.3800000000
104	1967.58333333407	320.7600000000
105	1967.66666666741	319.1000000000
106	1967.75000000075	319.2400000000
107	1967.83333333409	320.5600000000
108	1967.91666666743	321.8000000000
109	1968.00000000000	322.4000000000
110	1968.08333333411	322.9900000000
111	1968.16666666745	323.7300000000
112	1968.25000000079	324.8600000000
113	1968.33333333413	325.4000000000
114	1968.41666666747	325.2000000000
115	1968.50000000081	323.9800000000
116	1968.58333333415	321.9500000000
117	1968.66666666749	320.1800000000
118	1968.75000000084	320.0900000000
119	1968.83333333418	321.1600000000
120	1968.91666666752	322.7400000000
121	1969.00000000000	323.8300000000
122	1969.08333333420	324.2600000000
123	1969.16666666754	325.4700000000
124	1969.25000000088	326.5000000000
125	1969.33333333422	327.2100000000
126	1969.41666666756	326.5400000000
127	1969.50000000090	325.7200000000
128	1969.58333333424	323.5000000000
129	1969.66666666758	322.2200000000
130	1969.75000000092	321.6200000000
131	1969.83333333426	322.6900000000
132	1969.91666666760	323.9500000000
133	1970.00000000000	324.8900000000
134	1970.08333333428	325.8200000000
135	1970.16666666762	326.7700000000
136	1970.25000000096	327.9700000000
137	1970.33333333430	327.9100000000
138	1970.41666666764	327.5000000000
139	1970.50000000098	326.1800000000
140	1970.58333333433	324.5300000000
141	1970.66666666767	322.9300000000
142	1970.75000000101	322.9000000000
143	1970.83333333435	323.8500000000
144	1970.91666666769	324.9600000000
145	1971.00000000000	326.0100000000
146	1971.08333333437	326.5100000000
147	1971.16666666771	327.0100000000
148	1971.25000000105	327.6200000000
149	1971.33333333439	328.7600000000
150	1971.41666666773	328.4000000000
151	1971.50000000107	327.2000000000
152	1971.58333333441	325.2700000000
153	1971.66666666775	323.2000000000
154	1971.75000000109	323.4000000000
155	1971.83333333443	324.6300000000
156	1971.91666666777	325.8500000000
157	1972.00000000000	326.6000000000
158	1972.08333333445	327.4700000000
159	1972.16666666779	327.5800000000
160	1972.25000000113	329.5600000000
161	1972.33333333448	329.9000000000
162	1972.41666666782	328.9200000000
163	1972.50000000116	327.8800000000
164	1972.58333333450	326.1600000000
165	1972.66666666784	324.6800000000
166	1972.75000000118	325.0400000000
167	1972.83333333452	326.3400000000
168	1972.91666666786	327.3900000000
169	1973.00000000000	328.3700000000
170	1973.08333333454	329.4000000000
171	1973.16666666788	330.1400000000
172	1973.25000000122	331.3300000000
173	1973.33333333456	332.3100000000
174	1973.41666666790	331.9000000000
175	1973.50000000124	330.7000000000
176	1973.58333333458	329.1500000000
177	1973.66666666792	327.3500000000
178	1973.75000000126	327.0200000000
179	1973.83333333460	327.9900000000
180	1973.91666666794	328.4800000000
181	1974.00000000000	329.1800000000
182	1974.08333333463	330.5500000000
183	1974.16666666797	331.3200000000
184	1974.25000000131	332.4800000000
185	1974.33333333465	332.9200000000
186	1974.41666666799	332.0800000000
187	1974.50000000133	331.0100000000
188	1974.58333333467	329.2300000000
189	1974.66666666801	327.2700000000
190	1974.75000000135	327.2100000000
191	1974.83333333469	328.2900000000
192	1974.91666666803	329.4100000000
193	1975.00000000000	330.2300000000
194	1975.08333333471	331.2500000000
195	1975.16666666805	331.8700000000
196	1975.25000000139	333.1400000000
197	1975.33333333473	333.8000000000
198	1975.41666666807	333.4300000000
199	1975.50000000141	331.7300000000
200	1975.58333333475	329.9000000000
201	1975.66666666809	328.4000000000
202	1975.75000000143	328.1700000000
203	1975.83333333478	329.3200000000
204	1975.91666666812	330.5900000000
205	1976.00000000000	331.5800000000
206	1976.08333333480	332.3900000000
207	1976.16666666814	333.3300000000
208	1976.25000000148	334.4100000000
209	1976.33333333482	334.7100000000
210	1976.41666666816	334.1700000000
211	1976.50000000150	332.8900000000
212	1976.58333333484	330.7700000000
213	1976.66666666818	329.1400000000
214	1976.75000000152	328.7800000000
215	1976.83333333486	330.1400000000
216	1976.91666666820	331.5200000000
217	1977.00000000000	332.7500000000
218	1977.08333333488	333.2400000000
219	1977.16666666822	334.5300000000
220	1977.25000000156	335.9000000000
221	1977.33333333490	336.5700000000
222	1977.41666666824	336.1000000000
223	1977.50000000158	334.7600000000
224	1977.58333333493	332.5900000000
225	1977.66666666827	331.4200000000
226	1977.75000000161	330.9800000000
227	1977.83333333495	332.2400000000
228	1977.91666666829	333.6800000000
229	1978.00000000000	334.8000000000
230	1978.08333333497	335.2200000000
231	1978.16666666831	336.4700000000
232	1978.25000000165	337.5900000000
233	1978.33333333499	337.8400000000
234	1978.41666666833	337.7200000000
235	1978.50000000167	336.3700000000
236	1978.58333333501	334.5100000000
237	1978.66666666835	332.6000000000
238	1978.75000000169	332.3800000000
239	1978.83333333503	333.7500000000
240	1978.91666666837	334.7800000000
241	1979.00000000000	336.0500000000
242	1979.08333333505	336.5900000000
243	1979.16666666839	337.7900000000
244	1979.25000000173	338.7100000000
245	1979.33333333507	339.3000000000
246	1979.41666666842	339.1200000000
247	1979.50000000176	337.5600000000
248	1979.58333333510	335.9200000000
249	1979.66666666844	333.7500000000
250	1979.75000000178	333.7000000000
251	1979.83333333512	335.1200000000
252	1979.91666666846	336.5600000000
253	1980.00000000000	337.8400000000
254	1980.08333333514	338.1900000000
255	1980.16666666848	339.9100000000
256	1980.25000000182	340.6000000000
257	1980.33333333516	341.2900000000
258	1980.41666666850	341.0000000000
259	1980.50000000184	339.3900000000
260	1980.58333333518	337.4300000000
261	1980.66666666852	335.7200000000
262	1980.75000000186	335.8400000000
263	1980.83333333520	336.9300000000
264	1980.91666666854	338.0400000000
265	1981.00000000000	339.0600000000
266	1981.08333333522	340.3000000000
267	1981.16666666857	341.2100000000
268	1981.25000000191	342.3300000000
269	1981.33333333525	342.7400000000
270	1981.41666666859	342.0800000000
271	1981.50000000193	340.3200000000
272	1981.58333333527	338.2600000000
273	1981.66666666861	336.5200000000
274	1981.75000000195	336.6800000000
275	1981.83333333529	338.1900000000
276	1981.91666666863	339.4400000000
277	1982.00000000000	340.5700000000
278	1982.08333333531	341.4400000000
279	1982.16666666865	342.5300000000
280	1982.25000000199	343.3900000000
281	1982.33333333533	343.9600000000
282	1982.41666666867	343.1800000000
283	1982.50000000201	341.8800000000
284	1982.58333333535	339.6500000000
285	1982.66666666869	337.8100000000
286	1982.75000000203	337.6900000000
287	1982.83333333537	339.0900000000
288	1982.91666666872	340.3200000000
289	1983.00000000000	341.2000000000
290	1983.08333333540	342.3500000000
291	1983.16666666874	342.9300000000
292	1983.25000000208	344.7700000000
293	1983.33333333542	345.5800000000
294	1983.41666666876	345.1400000000
295	1983.50000000210	343.8100000000
296	1983.58333333544	342.2100000000
297	1983.66666666878	339.6900000000
298	1983.75000000212	339.8200000000
299	1983.83333333546	340.9800000000
300	1983.91666666880	342.8200000000
301	1984.00000000000	343.5200000000
302	1984.08333333548	344.3300000000
303	1984.16666666882	345.1100000000
304	1984.25000000216	346.8800000000
305	1984.33333333550	347.2500000000
306	1984.41666666884	346.6200000000
307	1984.50000000218	345.2200000000
308	1984.58333333552	343.1100000000
309	1984.66666666887	340.9000000000
310	1984.75000000221	341.1800000000
311	1984.83333333555	342.8000000000
312	1984.91666666889	344.0400000000
313	1985.00000000000	344.7900000000
314	1985.08333333557	345.8200000000
315	1985.16666666891	347.2500000000
316	1985.25000000225	348.1700000000
317	1985.33333333559	348.7400000000
318	1985.41666666893	348.0700000000
319	1985.50000000227	346.3800000000
320	1985.58333333561	344.5100000000
321	1985.66666666895	342.9200000000
322	1985.75000000229	342.6200000000
323	1985.83333333563	344.0600000000
324	1985.91666666897	345.3800000000
325	1986.00000000000	346.1100000000
326	1986.08333333565	346.7800000000
327	1986.16666666899	347.6800000000
328	1986.25000000233	349.3700000000
329	1986.33333333567	350.0300000000
330	1986.41666666902	349.3700000000
331	1986.50000000236	347.7600000000
332	1986.58333333570	345.7300000000
333	1986.66666666904	344.6800000000
334	1986.75000000238	343.9900000000
335	1986.83333333572	345.4800000000
336	1986.91666666906	346.7200000000
337	1987.00000000000	347.8400000000
338	1987.08333333574	348.2900000000
339	1987.16666666908	349.2300000000
340	1987.25000000242	350.8000000000
341	1987.33333333576	351.6600000000
342	1987.41666666910	351.0700000000
343	1987.50000000244	349.3300000000
344	1987.58333333578	347.9200000000
345	1987.66666666912	346.2700000000
346	1987.75000000246	346.1800000000
347	1987.83333333580	347.6400000000
348	1987.91666666914	348.7800000000
349	1988.00000000000	350.2500000000
350	1988.08333333582	351.5400000000
351	1988.16666666916	352.0500000000
352	1988.25000000251	353.4100000000
353	1988.33333333585	354.0400000000
354	1988.41666666919	353.6200000000
355	1988.50000000253	352.2200000000
356	1988.58333333587	350.2700000000
357	1988.66666666921	348.5500000000
358	1988.75000000255	348.7200000000
359	1988.83333333589	349.9100000000
360	1988.91666666923	351.1800000000
361	1989.00000000000	352.6000000000
362	1989.08333333591	352.9200000000
363	1989.16666666925	353.5300000000
364	1989.25000000259	355.2600000000
365	1989.33333333593	355.5200000000
366	1989.41666666927	354.9700000000
367	1989.50000000261	353.7500000000
368	1989.58333333595	351.5200000000
369	1989.66666666929	349.6400000000
370	1989.75000000263	349.8300000000
371	1989.83333333597	351.1400000000
372	1989.91666666931	352.3700000000
373	1990.00000000000	353.5000000000
374	1990.08333333600	354.5500000000
375	1990.16666666934	355.2300000000
376	1990.25000000268	356.0400000000
377	1990.33333333602	357.0000000000
378	1990.41666666936	356.0700000000
379	1990.50000000270	354.6700000000
380	1990.58333333604	352.7600000000
381	1990.66666666938	350.8200000000
382	1990.75000000272	351.0400000000
383	1990.83333333606	352.6900000000
384	1990.91666666940	354.0700000000
385	1991.00000000000	354.5900000000
386	1991.08333333608	355.6300000000
387	1991.16666666942	357.0300000000
388	1991.25000000276	358.4800000000
389	1991.33333333610	359.2200000000
390	1991.41666666944	358.1200000000
391	1991.50000000278	356.0600000000
392	1991.58333333612	353.9200000000
393	1991.66666666946	352.0500000000
394	1991.75000000280	352.1100000000
395	1991.83333333615	353.6400000000
396	1991.91666666949	354.8900000000
397	1992.00000000000	355.8800000000
398	1992.08333333617	356.6300000000
399	1992.16666666951	357.7200000000
400	1992.25000000285	359.0700000000
401	1992.33333333619	359.5800000000
402	1992.41666666953	359.1700000000
403	1992.50000000287	356.9400000000
404	1992.58333333621	354.9200000000
405	1992.66666666955	352.9400000000
406	1992.75000000289	353.2300000000
407	1992.83333333623	354.0900000000
408	1992.91666666957	355.3300000000
409	1993.00000000000	356.6300000000
410	1993.08333333625	357.1000000000
411	1993.16666666959	358.3200000000
412	1993.25000000293	359.4100000000
413	1993.33333333627	360.2300000000
414	1993.41666666961	359.5500000000
415	1993.50000000296	357.5300000000
416	1993.58333333630	355.4800000000
417	1993.66666666964	353.6700000000
418	1993.75000000298	353.9500000000
419	1993.83333333632	355.3000000000
420	1993.91666666966	356.7800000000
421	1994.00000000000	358.3400000000
422	1994.08333333634	358.8900000000
423	1994.16666666968	359.9500000000
424	1994.25000000302	361.2500000000
425	1994.33333333636	361.6700000000
426	1994.41666666970	360.9400000000
427	1994.50000000304	359.5500000000
428	1994.58333333638	357.4900000000
429	1994.66666666972	355.8400000000
430	1994.75000000306	356.0000000000
431	1994.83333333640	357.5900000000
432	1994.91666666974	359.0500000000
433	1995.00000000000	359.9800000000
434	1995.08333333642	361.0300000000
435	1995.16666666976	361.6600000000
436	1995.25000000310	363.4800000000
437	1995.33333333645	363.8200000000
438	1995.41666666979	363.3000000000
439	1995.50000000313	361.9400000000
440	1995.58333333647	359.5000000000
441	1995.66666666981	358.1100000000
442	1995.75000000315	357.8000000000
443	1995.83333333649	359.6100000000
444	1995.91666666983	360.7400000000
445	1996.00000000000	362.0900000000
446	1996.08333333651	363.2900000000
447	1996.16666666985	364.0600000000
448	1996.25000000319	364.7600000000
449	1996.33333333653	365.4500000000
450	1996.41666666987	365.0100000000
451	1996.50000000321	363.7000000000
452	1996.58333333655	361.5400000000
453	1996.66666666989	359.5100000000
454	1996.75000000323	359.6500000000
455	1996.83333333657	360.8000000000
456	1996.91666666991	362.3800000000
457	1997.00000000000	363.2300000000
458	1997.08333333660	364.0600000000
459	1997.16666666994	364.6100000000
460	1997.25000000328	366.4000000000
461	1997.33333333662	366.8400000000
462	1997.41666666996	365.6800000000
463	1997.50000000330	364.5200000000
464	1997.58333333664	362.5700000000
465	1997.66666666998	360.2400000000
466	1997.75000000332	360.8300000000
467	1997.83333333666	362.4900000000
468	1997.91666667000	364.3400000000
\.


--
-- Data for Name: Dim_TariffVersion; Type: TABLE DATA; Schema: wh_contract_catalog; Owner: -
--

COPY wh_contract_catalog."Dim_TariffVersion" ("Territory", "Fiscal_Year", "Band", "Revision", "Unit_Price") FROM stdin;
W	2025	1	1	12.5000
E	2025	1	2	11.0000
W	2026	2	1	10.0000
E	2025	1	1	12.5000
\.


--
-- Data for Name: Fact_UsageEvent; Type: TABLE DATA; Schema: wh_contract_catalog; Owner: -
--

COPY wh_contract_catalog."Fact_UsageEvent" ("Event_Number", "Area", "Fiscal_Year", "Segment", "Edition", "Units", "Amount") FROM stdin;
1	E	2025	1	1	2	25.00
2	E	2025	1	1	2	25.00
3	W	2026	2	1	2	20.00
4	E	2025	1	2	2	22.00
5	W	2025	1	1	3	37.50
\.


--
-- Data for Name: daxora_warehouse_publications_v1; Type: TABLE DATA; Schema: wh_contract_catalog; Owner: -
--

COPY wh_contract_catalog.daxora_warehouse_publications_v1 (publication_id, model_id, validated_at, manifest) FROM stdin;
a8c8ee5a-129e-475a-ae8f-b98698a12410	5c006491-7194-4dff-a86f-427fda11a7ce	2026-12-15 18:50:10.606745+04	{"tables": [{"runId": "34a65f61-1dca-4ba2-8e58-8efbd5d65df5", "loadMode": "Full", "rowsRead": 4, "semantics": {"role": "Dimension", "grain": "one row per territory + year_code + band + revision", "modelId": "5c006491-7194-4dff-a86f-427fda11a7ce", "catalogNote": null, "description": "Contract tariff versions, uniquely identified by territory, fiscal year, band and revision.", "factPattern": null, "businessName": "Tariff Version", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "territory", "aggregation": "CountDistinct", "description": "Territory is a String(4) identifier from dbo.tariff.territory.", "businessName": "Territory", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Identifier", "sourceName": "year_code", "aggregation": "CountDistinct", "description": "Year Code is a Int32 identifier from dbo.tariff.year_code.", "businessName": "Fiscal Year", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Identifier", "sourceName": "band", "aggregation": "CountDistinct", "description": "Band is a Int32 identifier from dbo.tariff.band.", "businessName": "Band", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Identifier", "sourceName": "revision", "aggregation": "CountDistinct", "description": "Revision is a Int32 identifier from dbo.tariff.revision.", "businessName": "Revision", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "unit_price", "aggregation": "None", "description": "Unit Price is a numeric measure at the grain of Tariff.", "businessName": "Unit Price", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["territory", "year_code", "band", "revision"], "descriptionSource": "Catalog", "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "321c6247-3393-46a2-999f-4b845e3842d0", "reconciled": true, "completedAt": "2026-12-15T14:49:46.5058877+00:00", "rowsWritten": 4, "qualityScore": null, "rowsRejected": 0, "sourceObject": "dbo.tariff", "outputColumns": [{"name": "Territory", "sources": ["source.territory"], "nullable": false, "operations": ["rename territory -> Territory", "convert varchar -> String(4)"], "canonicalType": "String(4)"}, {"name": "Fiscal_Year", "sources": ["source.year_code"], "nullable": false, "operations": ["rename year_code -> Fiscal_Year", "convert int -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Band", "sources": ["source.band"], "nullable": false, "operations": ["rename band -> Band", "convert int -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Revision", "sources": ["source.revision"], "nullable": false, "operations": ["rename revision -> Revision", "convert int -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Unit_Price", "sources": ["source.unit_price"], "nullable": true, "operations": ["rename unit_price -> Unit_Price", "convert decimal -> Decimal(13,4)", "trim"], "canonicalType": "Decimal(13,4)"}], "packageSha256": "82474252b184b21e763b9e7ec0373e1a3984d89372106887feab041fb8b60e0a", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_TariffVersion", "destinationSchema": "wh_contract_catalog", "destinationCatalog": {"columns": [{"name": "Territory", "type": "character varying(4)", "scale": 0, "nullable": false, "maxLength": 4, "precision": 0, "description": null}, {"name": "Fiscal_Year", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Band", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Revision", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Unit_Price", "type": "numeric(13,4)", "scale": 4, "nullable": true, "maxLength": -1, "precision": 13, "description": null}], "indexes": [{"name": "Dim_TariffVersion_pkey", "filter": null, "unique": true, "columns": [{"name": "Territory", "ordinal": 1, "included": false}, {"name": "Fiscal_Year", "ordinal": 2, "included": false}, {"name": "Band", "ordinal": 3, "included": false}, {"name": "Revision", "ordinal": 4, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "00ef1cea-2d5e-98ab-1fb9-89e4c0a1a964", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "5c006491-7194-4dff-a86f-427fda11a7ce", "catalogNote": null, "description": "Billable metered usage. Equal amounts on different event numbers are distinct events.", "factPattern": null, "businessName": "Usage Event", "orphanPolicy": 0, "relationships": [{"members": [{"source": "area", "target": "territory"}, {"source": "fy", "target": "year_code"}, {"source": "segment", "target": "band"}, {"source": "edition", "target": "revision"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "dbo.tariff", "matchedDistinct": 4, "publishedTarget": "wh_contract_catalog.Dim_TariffVersion", "comparedDistinct": 4, "completeEvidence": true, "destinationMembers": [{"source": "Area", "target": "Territory"}, {"source": "Fiscal_Year", "target": "Fiscal_Year"}, {"source": "Segment", "target": "Band"}, {"source": "Edition", "target": "Revision"}], "publishedTargetKey": null, "publishedForeignKey": null, "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from dbo.usage_event.event_no.", "businessName": "Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "area", "aggregation": "None", "description": "Area is a candidate reference on Usage Event. Use the approved relationship for its target and cardinality.", "businessName": "Area", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "fy", "aggregation": "None", "description": "Fy is a candidate reference on Usage Event. Use the approved relationship for its target and cardinality.", "businessName": "Fiscal Year", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "segment", "aggregation": "None", "description": "Segment is a candidate reference on Usage Event. Use the approved relationship for its target and cardinality.", "businessName": "Segment", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "edition", "aggregation": "None", "description": "Edition is a candidate reference on Usage Event. Use the approved relationship for its target and cardinality.", "businessName": "Edition", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "units", "aggregation": "None", "description": "Units is a Int32 attribute from dbo.usage_event.units.", "businessName": "Units", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "Sum", "description": "Amount is a numeric measure at the grain of Usage Event.", "businessName": "Amount", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "94c073b7-16f8-4124-a1ec-8a81dd4aa229", "reconciled": true, "completedAt": "2026-12-15T14:49:50.9687122+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "dbo.usage_event", "outputColumns": [{"name": "Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Event_Number", "convert int -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Area", "sources": ["source.area"], "nullable": false, "operations": ["rename area -> Area", "convert varchar -> String(4)"], "canonicalType": "String(4)"}, {"name": "Fiscal_Year", "sources": ["source.fy"], "nullable": false, "operations": ["rename fy -> Fiscal_Year", "convert int -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Segment", "sources": ["source.segment"], "nullable": false, "operations": ["rename segment -> Segment", "convert int -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Edition", "sources": ["source.edition"], "nullable": false, "operations": ["rename edition -> Edition", "convert int -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Units", "sources": ["source.units"], "nullable": false, "operations": ["rename units -> Units", "convert int -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Amount", "sources": ["source.amount"], "nullable": false, "operations": ["rename amount -> Amount", "convert decimal -> Decimal(12,2)", "trim"], "canonicalType": "Decimal(12,2)"}], "packageSha256": "fb80792721d3b7436627b0a23d58f00cceaf76af6306468d5d33fe14603a70c2", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Tariff Version", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_UsageEvent", "destinationSchema": "wh_contract_catalog", "destinationCatalog": {"columns": [{"name": "Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Area", "type": "character varying(4)", "scale": 0, "nullable": false, "maxLength": 4, "precision": 0, "description": null}, {"name": "Fiscal_Year", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Segment", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Edition", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Units", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Amount", "type": "numeric(12,2)", "scale": 2, "nullable": false, "maxLength": -1, "precision": 12, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}], "modelId": "5c006491-7194-4dff-a86f-427fda11a7ce", "executionId": "a8c8ee5a-129e-475a-ae8f-b98698a12410", "validatedAt": "2026-12-15T14:50:10.6067458+00:00", "publicationId": "a8c8ee5a-129e-475a-ae8f-b98698a12410", "contractVersion": 1, "referenceChecks": [{"source": "wh_contract_catalog.Fact_UsageEvent", "target": "wh_contract_catalog.Dim_TariffVersion", "members": [{"source": "Area", "target": "Territory"}, {"source": "Fiscal_Year", "target": "Fiscal_Year"}, {"source": "Segment", "target": "Band"}, {"source": "Edition", "target": "Revision"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 4, "comparedRows": 5, "distinctKeys": 4}]}
\.


--
-- Data for Name: Fact_MonthlyInternationalAirlinePassengers; Type: TABLE DATA; Schema: wh_documented_flights; Owner: -
--

COPY wh_documented_flights."Fact_MonthlyInternationalAirlinePassengers" ("Year", "Month", "Passengers_thousands") FROM stdin;
1949	January	112
1949	February	118
1949	March	132
1949	April	129
1949	May	121
1949	June	135
1949	July	148
1949	August	148
1949	September	136
1949	October	119
1949	November	104
1949	December	118
1950	January	115
1950	February	126
1950	March	141
1950	April	135
1950	May	125
1950	June	149
1950	July	170
1950	August	170
1950	September	158
1950	October	133
1950	November	114
1950	December	140
1951	January	145
1951	February	150
1951	March	178
1951	April	163
1951	May	172
1951	June	178
1951	July	199
1951	August	199
1951	September	184
1951	October	162
1951	November	146
1951	December	166
1952	January	171
1952	February	180
1952	March	193
1952	April	181
1952	May	183
1952	June	218
1952	July	230
1952	August	242
1952	September	209
1952	October	191
1952	November	172
1952	December	194
1953	January	196
1953	February	196
1953	March	236
1953	April	235
1953	May	229
1953	June	243
1953	July	264
1953	August	272
1953	September	237
1953	October	211
1953	November	180
1953	December	201
1954	January	204
1954	February	188
1954	March	235
1954	April	227
1954	May	234
1954	June	264
1954	July	302
1954	August	293
1954	September	259
1954	October	229
1954	November	203
1954	December	229
1955	January	242
1955	February	233
1955	March	267
1955	April	269
1955	May	270
1955	June	315
1955	July	364
1955	August	347
1955	September	312
1955	October	274
1955	November	237
1955	December	278
1956	January	284
1956	February	277
1956	March	317
1956	April	313
1956	May	318
1956	June	374
1956	July	413
1956	August	405
1956	September	355
1956	October	306
1956	November	271
1956	December	306
1957	January	315
1957	February	301
1957	March	356
1957	April	348
1957	May	355
1957	June	422
1957	July	465
1957	August	467
1957	September	404
1957	October	347
1957	November	305
1957	December	336
1958	January	340
1958	February	318
1958	March	362
1958	April	348
1958	May	363
1958	June	435
1958	July	491
1958	August	505
1958	September	404
1958	October	359
1958	November	310
1958	December	337
1959	January	360
1959	February	342
1959	March	406
1959	April	396
1959	May	420
1959	June	472
1959	July	548
1959	August	559
1959	September	463
1959	October	407
1959	November	362
1959	December	405
1960	January	417
1960	February	391
1960	March	419
1960	April	461
1960	May	472
1960	June	535
1960	July	622
1960	August	606
1960	September	508
1960	October	461
1960	November	390
1960	December	432
\.


--
-- Data for Name: Fact_Tips; Type: TABLE DATA; Schema: wh_documented_tips; Owner: -
--

COPY wh_documented_tips."Fact_Tips" ("Receipt_Number", "Total_Bill_USD", "Tip_Amount_USD", "Payer_Sex", "Smoker_Status", "Day_of_Week", "Meal_Time", "Party_Size") FROM stdin;
1	16.99	1.01	Female	No	Sun	Dinner	2
2	10.34	1.66	Male	No	Sun	Dinner	3
3	21.01	3.50	Male	No	Sun	Dinner	3
4	23.68	3.31	Male	No	Sun	Dinner	2
5	24.59	3.61	Female	No	Sun	Dinner	4
6	25.29	4.71	Male	No	Sun	Dinner	4
7	8.77	2.00	Male	No	Sun	Dinner	2
8	26.88	3.12	Male	No	Sun	Dinner	4
9	15.04	1.96	Male	No	Sun	Dinner	2
10	14.78	3.23	Male	No	Sun	Dinner	2
11	10.27	1.71	Male	No	Sun	Dinner	2
12	35.26	5.00	Female	No	Sun	Dinner	4
13	15.42	1.57	Male	No	Sun	Dinner	2
14	18.43	3.00	Male	No	Sun	Dinner	4
15	14.83	3.02	Female	No	Sun	Dinner	2
16	21.58	3.92	Male	No	Sun	Dinner	2
17	10.33	1.67	Female	No	Sun	Dinner	3
18	16.29	3.71	Male	No	Sun	Dinner	3
19	16.97	3.50	Female	No	Sun	Dinner	3
20	20.65	3.35	Male	No	Sat	Dinner	3
21	17.92	4.08	Male	No	Sat	Dinner	2
22	20.29	2.75	Female	No	Sat	Dinner	2
23	15.77	2.23	Female	No	Sat	Dinner	2
24	39.42	7.58	Male	No	Sat	Dinner	4
25	19.82	3.18	Male	No	Sat	Dinner	2
26	17.81	2.34	Male	No	Sat	Dinner	4
27	13.37	2.00	Male	No	Sat	Dinner	2
28	12.69	2.00	Male	No	Sat	Dinner	2
29	21.70	4.30	Male	No	Sat	Dinner	2
30	19.65	3.00	Female	No	Sat	Dinner	2
31	9.55	1.45	Male	No	Sat	Dinner	2
32	18.35	2.50	Male	No	Sat	Dinner	4
33	15.06	3.00	Female	No	Sat	Dinner	2
34	20.69	2.45	Female	No	Sat	Dinner	4
35	17.78	3.27	Male	No	Sat	Dinner	2
36	24.06	3.60	Male	No	Sat	Dinner	3
37	16.31	2.00	Male	No	Sat	Dinner	3
38	16.93	3.07	Female	No	Sat	Dinner	3
39	18.69	2.31	Male	No	Sat	Dinner	3
40	31.27	5.00	Male	No	Sat	Dinner	3
41	16.04	2.24	Male	No	Sat	Dinner	3
42	17.46	2.54	Male	No	Sun	Dinner	2
43	13.94	3.06	Male	No	Sun	Dinner	2
44	9.68	1.32	Male	No	Sun	Dinner	2
45	30.40	5.60	Male	No	Sun	Dinner	4
46	18.29	3.00	Male	No	Sun	Dinner	2
47	22.23	5.00	Male	No	Sun	Dinner	2
48	32.40	6.00	Male	No	Sun	Dinner	4
49	28.55	2.05	Male	No	Sun	Dinner	3
50	18.04	3.00	Male	No	Sun	Dinner	2
51	12.54	2.50	Male	No	Sun	Dinner	2
52	10.29	2.60	Female	No	Sun	Dinner	2
53	34.81	5.20	Female	No	Sun	Dinner	4
54	9.94	1.56	Male	No	Sun	Dinner	2
55	25.56	4.34	Male	No	Sun	Dinner	4
56	19.49	3.51	Male	No	Sun	Dinner	2
57	38.01	3.00	Male	Yes	Sat	Dinner	4
58	26.41	1.50	Female	No	Sat	Dinner	2
59	11.24	1.76	Male	Yes	Sat	Dinner	2
60	48.27	6.73	Male	No	Sat	Dinner	4
61	20.29	3.21	Male	Yes	Sat	Dinner	2
62	13.81	2.00	Male	Yes	Sat	Dinner	2
63	11.02	1.98	Male	Yes	Sat	Dinner	2
64	18.29	3.76	Male	Yes	Sat	Dinner	4
65	17.59	2.64	Male	No	Sat	Dinner	3
66	20.08	3.15	Male	No	Sat	Dinner	3
67	16.45	2.47	Female	No	Sat	Dinner	2
68	3.07	1.00	Female	Yes	Sat	Dinner	1
69	20.23	2.01	Male	No	Sat	Dinner	2
70	15.01	2.09	Male	Yes	Sat	Dinner	2
71	12.02	1.97	Male	No	Sat	Dinner	2
72	17.07	3.00	Female	No	Sat	Dinner	3
73	26.86	3.14	Female	Yes	Sat	Dinner	2
74	25.28	5.00	Female	Yes	Sat	Dinner	2
75	14.73	2.20	Female	No	Sat	Dinner	2
76	10.51	1.25	Male	No	Sat	Dinner	2
77	17.92	3.08	Male	Yes	Sat	Dinner	2
78	27.20	4.00	Male	No	Thur	Lunch	4
79	22.76	3.00	Male	No	Thur	Lunch	2
80	17.29	2.71	Male	No	Thur	Lunch	2
81	19.44	3.00	Male	Yes	Thur	Lunch	2
82	16.66	3.40	Male	No	Thur	Lunch	2
83	10.07	1.83	Female	No	Thur	Lunch	1
84	32.68	5.00	Male	Yes	Thur	Lunch	2
85	15.98	2.03	Male	No	Thur	Lunch	2
86	34.83	5.17	Female	No	Thur	Lunch	4
87	13.03	2.00	Male	No	Thur	Lunch	2
88	18.28	4.00	Male	No	Thur	Lunch	2
89	24.71	5.85	Male	No	Thur	Lunch	2
90	21.16	3.00	Male	No	Thur	Lunch	2
91	28.97	3.00	Male	Yes	Fri	Dinner	2
92	22.49	3.50	Male	No	Fri	Dinner	2
93	5.75	1.00	Female	Yes	Fri	Dinner	2
94	16.32	4.30	Female	Yes	Fri	Dinner	2
95	22.75	3.25	Female	No	Fri	Dinner	2
96	40.17	4.73	Male	Yes	Fri	Dinner	4
97	27.28	4.00	Male	Yes	Fri	Dinner	2
98	12.03	1.50	Male	Yes	Fri	Dinner	2
99	21.01	3.00	Male	Yes	Fri	Dinner	2
100	12.46	1.50	Male	No	Fri	Dinner	2
101	11.35	2.50	Female	Yes	Fri	Dinner	2
102	15.38	3.00	Female	Yes	Fri	Dinner	2
103	44.30	2.50	Female	Yes	Sat	Dinner	3
104	22.42	3.48	Female	Yes	Sat	Dinner	2
105	20.92	4.08	Female	No	Sat	Dinner	2
106	15.36	1.64	Male	Yes	Sat	Dinner	2
107	20.49	4.06	Male	Yes	Sat	Dinner	2
108	25.21	4.29	Male	Yes	Sat	Dinner	2
109	18.24	3.76	Male	No	Sat	Dinner	2
110	14.31	4.00	Female	Yes	Sat	Dinner	2
111	14.00	3.00	Male	No	Sat	Dinner	2
112	7.25	1.00	Female	No	Sat	Dinner	1
113	38.07	4.00	Male	No	Sun	Dinner	3
114	23.95	2.55	Male	No	Sun	Dinner	2
115	25.71	4.00	Female	No	Sun	Dinner	3
116	17.31	3.50	Female	No	Sun	Dinner	2
117	29.93	5.07	Male	No	Sun	Dinner	4
118	10.65	1.50	Female	No	Thur	Lunch	2
119	12.43	1.80	Female	No	Thur	Lunch	2
120	24.08	2.92	Female	No	Thur	Lunch	4
121	11.69	2.31	Male	No	Thur	Lunch	2
122	13.42	1.68	Female	No	Thur	Lunch	2
123	14.26	2.50	Male	No	Thur	Lunch	2
124	15.95	2.00	Male	No	Thur	Lunch	2
125	12.48	2.52	Female	No	Thur	Lunch	2
126	29.80	4.20	Female	No	Thur	Lunch	6
127	8.52	1.48	Male	No	Thur	Lunch	2
128	14.52	2.00	Female	No	Thur	Lunch	2
129	11.38	2.00	Female	No	Thur	Lunch	2
130	22.82	2.18	Male	No	Thur	Lunch	3
131	19.08	1.50	Male	No	Thur	Lunch	2
132	20.27	2.83	Female	No	Thur	Lunch	2
133	11.17	1.50	Female	No	Thur	Lunch	2
134	12.26	2.00	Female	No	Thur	Lunch	2
135	18.26	3.25	Female	No	Thur	Lunch	2
136	8.51	1.25	Female	No	Thur	Lunch	2
137	10.33	2.00	Female	No	Thur	Lunch	2
138	14.15	2.00	Female	No	Thur	Lunch	2
139	16.00	2.00	Male	Yes	Thur	Lunch	2
140	13.16	2.75	Female	No	Thur	Lunch	2
141	17.47	3.50	Female	No	Thur	Lunch	2
142	34.30	6.70	Male	No	Thur	Lunch	6
143	41.19	5.00	Male	No	Thur	Lunch	5
144	27.05	5.00	Female	No	Thur	Lunch	6
145	16.43	2.30	Female	No	Thur	Lunch	2
146	8.35	1.50	Female	No	Thur	Lunch	2
147	18.64	1.36	Female	No	Thur	Lunch	3
148	11.87	1.63	Female	No	Thur	Lunch	2
149	9.78	1.73	Male	No	Thur	Lunch	2
150	7.51	2.00	Male	No	Thur	Lunch	2
151	14.07	2.50	Male	No	Sun	Dinner	2
152	13.13	2.00	Male	No	Sun	Dinner	2
153	17.26	2.74	Male	No	Sun	Dinner	3
154	24.55	2.00	Male	No	Sun	Dinner	4
155	19.77	2.00	Male	No	Sun	Dinner	4
156	29.85	5.14	Female	No	Sun	Dinner	5
157	48.17	5.00	Male	No	Sun	Dinner	6
158	25.00	3.75	Female	No	Sun	Dinner	4
159	13.39	2.61	Female	No	Sun	Dinner	2
160	16.49	2.00	Male	No	Sun	Dinner	4
161	21.50	3.50	Male	No	Sun	Dinner	4
162	12.66	2.50	Male	No	Sun	Dinner	2
163	16.21	2.00	Female	No	Sun	Dinner	3
164	13.81	2.00	Male	No	Sun	Dinner	2
165	17.51	3.00	Female	Yes	Sun	Dinner	2
166	24.52	3.48	Male	No	Sun	Dinner	3
167	20.76	2.24	Male	No	Sun	Dinner	2
168	31.71	4.50	Male	No	Sun	Dinner	4
169	10.59	1.61	Female	Yes	Sat	Dinner	2
170	10.63	2.00	Female	Yes	Sat	Dinner	2
171	50.81	10.00	Male	Yes	Sat	Dinner	3
172	15.81	3.16	Male	Yes	Sat	Dinner	2
173	7.25	5.15	Male	Yes	Sun	Dinner	2
174	31.85	3.18	Male	Yes	Sun	Dinner	2
175	16.82	4.00	Male	Yes	Sun	Dinner	2
176	32.90	3.11	Male	Yes	Sun	Dinner	2
177	17.89	2.00	Male	Yes	Sun	Dinner	2
178	14.48	2.00	Male	Yes	Sun	Dinner	2
179	9.60	4.00	Female	Yes	Sun	Dinner	2
180	34.63	3.55	Male	Yes	Sun	Dinner	2
181	34.65	3.68	Male	Yes	Sun	Dinner	4
182	23.33	5.65	Male	Yes	Sun	Dinner	2
183	45.35	3.50	Male	Yes	Sun	Dinner	3
184	23.17	6.50	Male	Yes	Sun	Dinner	4
185	40.55	3.00	Male	Yes	Sun	Dinner	2
186	20.69	5.00	Male	No	Sun	Dinner	5
187	20.90	3.50	Female	Yes	Sun	Dinner	3
188	30.46	2.00	Male	Yes	Sun	Dinner	5
189	18.15	3.50	Female	Yes	Sun	Dinner	3
190	23.10	4.00	Male	Yes	Sun	Dinner	3
191	15.69	1.50	Male	Yes	Sun	Dinner	2
192	19.81	4.19	Female	Yes	Thur	Lunch	2
193	28.44	2.56	Male	Yes	Thur	Lunch	2
194	15.48	2.02	Male	Yes	Thur	Lunch	2
195	16.58	4.00	Male	Yes	Thur	Lunch	2
196	7.56	1.44	Male	No	Thur	Lunch	2
197	10.34	2.00	Male	Yes	Thur	Lunch	2
198	43.11	5.00	Female	Yes	Thur	Lunch	4
199	13.00	2.00	Female	Yes	Thur	Lunch	2
200	13.51	2.00	Male	Yes	Thur	Lunch	2
201	18.71	4.00	Male	Yes	Thur	Lunch	3
202	12.74	2.01	Female	Yes	Thur	Lunch	2
203	13.00	2.00	Female	Yes	Thur	Lunch	2
204	16.40	2.50	Female	Yes	Thur	Lunch	2
205	20.53	4.00	Male	Yes	Thur	Lunch	4
206	16.47	3.23	Female	Yes	Thur	Lunch	3
207	26.59	3.41	Male	Yes	Sat	Dinner	3
208	38.73	3.00	Male	Yes	Sat	Dinner	4
209	24.27	2.03	Male	Yes	Sat	Dinner	2
210	12.76	2.23	Female	Yes	Sat	Dinner	2
211	30.06	2.00	Male	Yes	Sat	Dinner	3
212	25.89	5.16	Male	Yes	Sat	Dinner	4
213	48.33	9.00	Male	No	Sat	Dinner	4
214	13.27	2.50	Female	Yes	Sat	Dinner	2
215	28.17	6.50	Female	Yes	Sat	Dinner	3
216	12.90	1.10	Female	Yes	Sat	Dinner	2
217	28.15	3.00	Male	Yes	Sat	Dinner	5
218	11.59	1.50	Male	Yes	Sat	Dinner	2
219	7.74	1.44	Male	Yes	Sat	Dinner	2
220	30.14	3.09	Female	Yes	Sat	Dinner	4
221	12.16	2.20	Male	Yes	Fri	Lunch	2
222	13.42	3.48	Female	Yes	Fri	Lunch	2
223	8.58	1.92	Male	Yes	Fri	Lunch	1
224	15.98	3.00	Female	No	Fri	Lunch	3
225	13.42	1.58	Male	Yes	Fri	Lunch	2
226	16.27	2.50	Female	Yes	Fri	Lunch	2
227	10.09	2.00	Female	Yes	Fri	Lunch	2
228	20.45	3.00	Male	No	Sat	Dinner	4
229	13.28	2.72	Male	No	Sat	Dinner	2
230	22.12	2.88	Female	Yes	Sat	Dinner	2
231	24.01	2.00	Male	Yes	Sat	Dinner	4
232	15.69	3.00	Male	Yes	Sat	Dinner	3
233	11.61	3.39	Male	No	Sat	Dinner	2
234	10.77	1.47	Male	No	Sat	Dinner	2
235	15.53	3.00	Male	Yes	Sat	Dinner	2
236	10.07	1.25	Male	No	Sat	Dinner	2
237	12.60	1.00	Male	Yes	Sat	Dinner	2
238	32.83	1.17	Male	Yes	Sat	Dinner	2
239	35.83	4.67	Female	No	Sat	Dinner	3
240	29.03	5.92	Male	No	Sat	Dinner	3
241	27.18	2.00	Female	Yes	Sat	Dinner	2
242	22.67	2.00	Male	Yes	Sat	Dinner	2
243	17.82	1.75	Male	No	Sat	Dinner	2
244	18.78	3.00	Female	No	Thur	Dinner	2
\.


--
-- Data for Name: Dim_Adjuster; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Adjuster" ("Adjuster_Code", "Adjuster_Description") FROM stdin;
11100	First adjuster
11101	Other adjuster
11102	Third adjuster
\.


--
-- Data for Name: Dim_Asset; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Asset" ("Asset_Code", "Asset_Description") FROM stdin;
41000	First asset
41001	Other asset
41002	Third asset
\.


--
-- Data for Name: Dim_BookingChannel; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_BookingChannel" ("Booking_Channel_Code", "Booking_Channel_Description") FROM stdin;
61200	First booking_channel
61201	Other booking_channel
61202	Third booking_channel
\.


--
-- Data for Name: Dim_Campus; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Campus" ("Campus_Code", "Campus_Description") FROM stdin;
71200	First campus
71201	Other campus
71202	Third campus
\.


--
-- Data for Name: Dim_Carrier; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Carrier" ("Carrier_Code", "Carrier_Description") FROM stdin;
21000	First carrier
21001	Other carrier
21002	Third carrier
\.


--
-- Data for Name: Dim_Commodity; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Commodity" ("Commodity_Code", "Commodity_Description") FROM stdin;
1200	First commodity
1201	Other commodity
1202	Third commodity
\.


--
-- Data for Name: Dim_Course; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Course" ("Course_Code", "Course_Description") FROM stdin;
71100	First course
71101	Other course
71102	Third course
\.


--
-- Data for Name: Dim_Department; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Department" ("Department_Code", "Department_Description") FROM stdin;
31100	First department
31101	Other department
31102	Third department
\.


--
-- Data for Name: Dim_Depot; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Depot" ("Depot_Code", "Depot_Description") FROM stdin;
21100	First depot
21101	Other depot
21102	Third depot
\.


--
-- Data for Name: Dim_Employee; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Employee" ("Employee_Code", "Employee_Description") FROM stdin;
31000	First employee
31001	Other employee
31002	Third employee
\.


--
-- Data for Name: Dim_Grade; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Grade" ("Grade_Code", "Grade_Description") FROM stdin;
31200	First grade
31201	Other grade
31202	Third grade
\.


--
-- Data for Name: Dim_Hotel; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Hotel" ("Hotel_Code", "Hotel_Description") FROM stdin;
61000	First hotel
61001	Other hotel
61002	Third hotel
\.


--
-- Data for Name: Dim_Network; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Network" ("Network_Code", "Network_Description") FROM stdin;
51100	First network
51101	Other network
51102	Third network
\.


--
-- Data for Name: Dim_Peril; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Peril" ("Peril_Code", "Peril_Description") FROM stdin;
11200	First peril
11201	Other peril
11202	Third peril
\.


--
-- Data for Name: Dim_Policy; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Policy" ("Policy_Code", "Policy_Description") FROM stdin;
11000	First policy
11001	Other policy
11002	Third policy
\.


--
-- Data for Name: Dim_RoomClass; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_RoomClass" ("Room_Class_Code", "Room_Class_Description") FROM stdin;
61100	First room_class
61101	Other room_class
61102	Third room_class
\.


--
-- Data for Name: Dim_Route; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Route" ("Route_Code", "Route_Description") FROM stdin;
21200	First route
21201	Other route
21202	Third route
\.


--
-- Data for Name: Dim_Student; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Student" ("Student_Code", "Student_Description") FROM stdin;
71000	First student
71001	Other student
71002	Third student
\.


--
-- Data for Name: Dim_Subscriber; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Subscriber" ("Subscriber_Code", "Subscriber_Description") FROM stdin;
51000	First subscriber
51001	Other subscriber
51002	Third subscriber
\.


--
-- Data for Name: Dim_Supplier; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Supplier" ("Supplier_Code", "Supplier_Description") FROM stdin;
1000	First supplier
1001	Other supplier
1002	Third supplier
\.


--
-- Data for Name: Dim_Tariff; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Tariff" ("Tariff_Code", "Tariff_Description") FROM stdin;
51200	First tariff
51201	Other tariff
51202	Third tariff
\.


--
-- Data for Name: Dim_Technician; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Technician" ("Technician_Code", "Technician_Description") FROM stdin;
41100	First technician
41101	Other technician
41102	Third technician
\.


--
-- Data for Name: Dim_Warehouse; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Warehouse" ("Warehouse_Code", "Warehouse_Description") FROM stdin;
1100	First warehouse
1101	Other warehouse
1102	Third warehouse
\.


--
-- Data for Name: Dim_Workshop; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Dim_Workshop" ("Workshop_Code", "Workshop_Description") FROM stdin;
41200	First workshop
41201	Other workshop
41202	Third workshop
\.


--
-- Data for Name: Fact_Charge; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Fact_Charge" ("Charge_Event_Number", "Subscriber_Reference", "Network_Reference", "Tariff_Reference", "Posted_Date", "Charge_Amount_USD") FROM stdin;
51901	51001	51101	51201	2024-01-02 00:00:00	10.00
51902	51002	51102	51202	2024-01-03 00:00:00	10.00
51903	51000	51100	51200	2024-01-04 00:00:00	-2.50
51904	51001	51101	51201	2024-01-05 00:00:00	10.00
51905	51002	51102	51202	2024-01-06 00:00:00	10.00
\.


--
-- Data for Name: Fact_Claim; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Fact_Claim" ("Claim_Event_Number", "Policy_Reference", "Adjuster_Reference", "Peril_Reference", "Posted_Date", "Claim_Amount_USD") FROM stdin;
11901	11001	11101	11201	2024-01-02 00:00:00	10.00
11902	11002	11102	11202	2024-01-03 00:00:00	10.00
11903	11000	11100	11200	2024-01-04 00:00:00	-2.50
11904	11001	11101	11201	2024-01-05 00:00:00	10.00
11905	11002	11102	11202	2024-01-06 00:00:00	10.00
\.


--
-- Data for Name: Fact_Earning; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Fact_Earning" ("Earning_Event_Number", "Employee_Reference", "Department_Reference", "Grade_Reference", "Posted_Date", "Earning_Amount_USD") FROM stdin;
31901	31001	31101	31201	2024-01-02 00:00:00	10.00
31902	31002	31102	31202	2024-01-03 00:00:00	10.00
31903	31000	31100	31200	2024-01-04 00:00:00	-2.50
31904	31001	31101	31201	2024-01-05 00:00:00	10.00
31905	31002	31102	31202	2024-01-06 00:00:00	10.00
\.


--
-- Data for Name: Fact_Purchase; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Fact_Purchase" ("Purchase_Event_Number", "Supplier_Reference", "Warehouse_Reference", "Commodity_Reference", "Posted_Date", "Purchase_Amount_USD") FROM stdin;
1901	1001	1101	1201	2024-01-02 00:00:00	10.00
1902	1002	1102	1202	2024-01-03 00:00:00	10.00
1903	1000	1100	1200	2024-01-04 00:00:00	-2.50
1904	1001	1101	1201	2024-01-05 00:00:00	10.00
1905	1002	1102	1202	2024-01-06 00:00:00	10.00
\.


--
-- Data for Name: Fact_Service; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Fact_Service" ("Service_Event_Number", "Asset_Reference", "Technician_Reference", "Workshop_Reference", "Posted_Date", "Service_Amount_USD") FROM stdin;
41901	41001	41101	41201	2024-01-02 00:00:00	10.00
41902	41002	41102	41202	2024-01-03 00:00:00	10.00
41903	41000	41100	41200	2024-01-04 00:00:00	-2.50
41904	41001	41101	41201	2024-01-05 00:00:00	10.00
41905	41002	41102	41202	2024-01-06 00:00:00	10.00
\.


--
-- Data for Name: Fact_Shipment; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Fact_Shipment" ("Shipment_Event_Number", "Carrier_Reference", "Depot_Reference", "Route_Reference", "Posted_Date", "Shipment_Amount_USD") FROM stdin;
21901	21001	21101	21201	2024-01-02 00:00:00	10.00
21902	21002	21102	21202	2024-01-03 00:00:00	10.00
21903	21000	21100	21200	2024-01-04 00:00:00	-2.50
21904	21001	21101	21201	2024-01-05 00:00:00	10.00
21905	21002	21102	21202	2024-01-06 00:00:00	10.00
\.


--
-- Data for Name: Fact_Stay; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Fact_Stay" ("Stay_Event_Number", "Hotel_Reference", "Room_Class_Reference", "Booking_Channel_Reference", "Posted_Date", "Stay_Amount_USD") FROM stdin;
61901	61001	61101	61201	2024-01-02 00:00:00	10.00
61902	61002	61102	61202	2024-01-03 00:00:00	10.00
61903	61000	61100	61200	2024-01-04 00:00:00	-2.50
61904	61001	61101	61201	2024-01-05 00:00:00	10.00
61905	61002	61102	61202	2024-01-06 00:00:00	10.00
\.


--
-- Data for Name: Fact_Tuition; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32."Fact_Tuition" ("Tuition_Event_Number", "Student_Reference", "Course_Reference", "Campus_Reference", "Posted_Date", "Tuition_Amount_USD") FROM stdin;
71901	71001	71101	71201	2024-01-02 00:00:00	10.00
71902	71002	71102	71202	2024-01-03 00:00:00	10.00
71903	71000	71100	71200	2024-01-04 00:00:00	-2.50
71904	71001	71101	71201	2024-01-05 00:00:00	10.00
71905	71002	71102	71202	2024-01-06 00:00:00	10.00
\.


--
-- Data for Name: daxora_warehouse_publications_v1; Type: TABLE DATA; Schema: wh_domains32; Owner: -
--

COPY wh_domains32.daxora_warehouse_publications_v1 (publication_id, model_id, validated_at, manifest) FROM stdin;
e578a571-0186-4b0e-8be4-bc83f74fd3f8	637a375c-ebf3-4a6b-be2d-c503c4ef813f	2026-12-15 19:12:35.902725+04	{"tables": [{"runId": "ed16c50d-7235-0cff-bd3d-c034f29cd112", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Adjuster reference dimension with code and description.", "factPattern": null, "businessName": "Adjuster", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.adjuster.code.", "businessName": "Adjuster Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.adjuster.description.", "businessName": "Adjuster Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "c5c2e1f8-34af-4ec2-a0ec-32df761263ee", "reconciled": true, "completedAt": "2026-12-15T15:01:51.4998241+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.adjuster", "outputColumns": [{"name": "Adjuster_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Adjuster_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Adjuster_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Adjuster_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "38fe29994c25d897a2b815ce9f8ee760f00708c9aee855677e1985d0b3c20927", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Adjuster", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Adjuster_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Adjuster_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Adjuster_pkey", "filter": null, "unique": true, "columns": [{"name": "Adjuster_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "1a1f5cb0-a636-725b-d34a-38ba4a456b1a", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Asset reference dimension with code and description.", "factPattern": null, "businessName": "Asset", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.asset.code.", "businessName": "Asset Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.asset.description.", "businessName": "Asset Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "22d8eaae-dd1d-47f3-9659-ffacafb8581f", "reconciled": true, "completedAt": "2026-12-15T15:02:11.7774573+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.asset", "outputColumns": [{"name": "Asset_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Asset_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Asset_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Asset_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "c271506c0329ec69af03cb90e72f54f5fa4202399166841401a46df5e495f066", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Asset", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Asset_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Asset_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Asset_pkey", "filter": null, "unique": true, "columns": [{"name": "Asset_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "308b3770-c8df-0c4b-2b02-3b6340d15834", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Booking channel reference dimension with code and description.", "factPattern": null, "businessName": "Booking Channel", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.booking_channel.code.", "businessName": "Booking Channel Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.booking_channel.description.", "businessName": "Booking Channel Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "adf8216e-c829-40f4-98af-6be4009a8788", "reconciled": true, "completedAt": "2026-12-15T15:02:32.0137936+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.booking_channel", "outputColumns": [{"name": "Booking_Channel_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Booking_Channel_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Booking_Channel_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Booking_Channel_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "8479b1312454760553a89a352b87c29d5f1aab96a039966512c20e9dfe3be35e", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_BookingChannel", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Booking_Channel_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Booking_Channel_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_BookingChannel_pkey", "filter": null, "unique": true, "columns": [{"name": "Booking_Channel_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "af2259e7-5fd3-f145-90fd-36b1556629d6", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Campus reference dimension with code and description.", "factPattern": null, "businessName": "Campus", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.campus.code.", "businessName": "Campus Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.campus.description.", "businessName": "Campus Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "5ce9f5b8-1ee1-429b-af76-bcc0a62fb6fd", "reconciled": true, "completedAt": "2026-12-15T15:02:52.2333074+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.campus", "outputColumns": [{"name": "Campus_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Campus_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Campus_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Campus_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "be1a830e3318661f62102fba0c3643cb9dec09bd53e14a3dc263557679f732f0", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Campus", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Campus_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Campus_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Campus_pkey", "filter": null, "unique": true, "columns": [{"name": "Campus_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "b32062b8-1f8b-b75b-67e2-b70844987b10", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Carrier reference dimension with code and description.", "factPattern": null, "businessName": "Carrier", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.carrier.code.", "businessName": "Carrier Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.carrier.description.", "businessName": "Carrier Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "2ad0b2db-e852-4f67-8e76-3443922feb88", "reconciled": true, "completedAt": "2026-12-15T15:03:12.4285252+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.carrier", "outputColumns": [{"name": "Carrier_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Carrier_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Carrier_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Carrier_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "33f0077ae6005777da474e777a43e102b3a9cf2f1029da49eb0fab4052eab7c5", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Carrier", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Carrier_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Carrier_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Carrier_pkey", "filter": null, "unique": true, "columns": [{"name": "Carrier_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "f15ec773-7233-a2b8-992b-d83adc9460f6", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Commodity reference dimension with code and description.", "factPattern": null, "businessName": "Commodity", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.commodity.code.", "businessName": "Commodity Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.commodity.description.", "businessName": "Commodity Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "ef0efe4b-b2ce-41aa-ad1a-3ac337faf34b", "reconciled": true, "completedAt": "2026-12-15T15:03:32.5968631+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.commodity", "outputColumns": [{"name": "Commodity_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Commodity_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Commodity_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Commodity_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "4840662f47b38d5f1b824b6d600cefa2559c399a793ea99bfe20b1b4820856f0", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Commodity", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Commodity_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Commodity_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Commodity_pkey", "filter": null, "unique": true, "columns": [{"name": "Commodity_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "454ac4ca-d668-a339-c5ae-d5fd3fccc508", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Course reference dimension with code and description.", "factPattern": null, "businessName": "Course", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.course.code.", "businessName": "Course Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.course.description.", "businessName": "Course Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "7448aba9-d4f6-4f5e-9174-42e0886dc541", "reconciled": true, "completedAt": "2026-12-15T15:03:52.8098952+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.course", "outputColumns": [{"name": "Course_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Course_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Course_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Course_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "46804bdf72d71e0023544587199ed718bcd39a8415e890208a88fa15700a7709", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Course", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Course_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Course_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Course_pkey", "filter": null, "unique": true, "columns": [{"name": "Course_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "f59c6fc0-16a2-38d9-4d5f-2309372da664", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Department reference dimension with code and description.", "factPattern": null, "businessName": "Department", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.department.code.", "businessName": "Department Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.department.description.", "businessName": "Department Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "6add43b1-f8cf-4b29-b2f0-2b2fbca287b1", "reconciled": true, "completedAt": "2026-12-15T15:04:12.96638+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.department", "outputColumns": [{"name": "Department_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Department_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Department_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Department_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "ab155215dc504359462b67680be1673bc4632bb3d5803b12196f193c78764b62", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Department", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Department_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Department_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Department_pkey", "filter": null, "unique": true, "columns": [{"name": "Department_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "bc260ceb-b2a0-a043-a56a-e33c8b58859d", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Depot reference dimension with code and description.", "factPattern": null, "businessName": "Depot", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.depot.code.", "businessName": "Depot Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.depot.description.", "businessName": "Depot Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "0dfb4859-b335-4000-9805-57bf8a9aa9df", "reconciled": true, "completedAt": "2026-12-15T15:04:33.1309762+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.depot", "outputColumns": [{"name": "Depot_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Depot_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Depot_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Depot_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "969a82945ca513e8199fa41353a0eb60db57f3515c57a147cd758b6cae341d41", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Depot", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Depot_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Depot_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Depot_pkey", "filter": null, "unique": true, "columns": [{"name": "Depot_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "1ea93dd3-b284-1bd2-b4a7-e468616a0b97", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Employee reference dimension with code and description.", "factPattern": null, "businessName": "Employee", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.employee.code.", "businessName": "Employee Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.employee.description.", "businessName": "Employee Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "41459dbc-fda5-4729-80b7-9509806024e2", "reconciled": true, "completedAt": "2026-12-15T15:04:51.3217624+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.employee", "outputColumns": [{"name": "Employee_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Employee_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Employee_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Employee_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "a97ab33b507beb582a3ad6f0c657f81a2cd54987b552456bd100217aaa2c1945", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Employee", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Employee_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Employee_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Employee_pkey", "filter": null, "unique": true, "columns": [{"name": "Employee_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "b6e62603-5d9c-1165-fa60-851de8306d3c", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Grade reference dimension with code and description.", "factPattern": null, "businessName": "Grade", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.grade.code.", "businessName": "Grade Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.grade.description.", "businessName": "Grade Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "6cb899b1-bd8d-4713-bea0-a821c90811bf", "reconciled": true, "completedAt": "2026-12-15T15:05:11.5210539+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.grade", "outputColumns": [{"name": "Grade_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Grade_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Grade_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Grade_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "e4ee83f71fd1bb526749156d5172e3d728df7123095cb7d4a39bbdeae68edef5", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Grade", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Grade_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Grade_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Grade_pkey", "filter": null, "unique": true, "columns": [{"name": "Grade_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "3487e0e5-aed5-6629-4786-3aa39f7ed775", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Hotel reference dimension with code and description.", "factPattern": null, "businessName": "Hotel", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.hotel.code.", "businessName": "Hotel Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.hotel.description.", "businessName": "Hotel Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "722b8c3e-7890-4aa3-8496-8906a707bfa2", "reconciled": true, "completedAt": "2026-12-15T15:05:31.7674757+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.hotel", "outputColumns": [{"name": "Hotel_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Hotel_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Hotel_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Hotel_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "5c9bbb3c3975b7c98876800501cb2674c77cbd2794ade0b11f5800638b6a074f", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Hotel", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Hotel_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Hotel_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Hotel_pkey", "filter": null, "unique": true, "columns": [{"name": "Hotel_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "a040c52a-3168-9121-7592-d85ce28f6386", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Network reference dimension with code and description.", "factPattern": null, "businessName": "Network", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.network.code.", "businessName": "Network Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.network.description.", "businessName": "Network Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "1eccd0dd-0baa-4aba-b752-20bfbd941dc6", "reconciled": true, "completedAt": "2026-12-15T15:05:51.9626002+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.network", "outputColumns": [{"name": "Network_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Network_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Network_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Network_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "d463873b7fa432432f6ea668508627c328d99bf4e36f66f9447da434bfb36568", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Network", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Network_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Network_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Network_pkey", "filter": null, "unique": true, "columns": [{"name": "Network_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "8f4afe6a-c5cd-b93b-4290-1df79b359898", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Peril reference dimension with code and description.", "factPattern": null, "businessName": "Peril", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.peril.code.", "businessName": "Peril Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.peril.description.", "businessName": "Peril Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "56337d33-3fa1-481c-8dcd-bf76b57d699c", "reconciled": true, "completedAt": "2026-12-15T15:06:12.1569049+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.peril", "outputColumns": [{"name": "Peril_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Peril_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Peril_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Peril_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "2c0385499fc73e4da11e71e4a19ec452351951ead5e905a0f0f315afae8c379c", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Peril", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Peril_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Peril_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Peril_pkey", "filter": null, "unique": true, "columns": [{"name": "Peril_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "eb98ffa9-43d7-389b-f939-1a3cd7675886", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Policy reference dimension with code and description.", "factPattern": null, "businessName": "Policy", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.policy.code.", "businessName": "Policy Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.policy.description.", "businessName": "Policy Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "ba528330-556e-4be5-ac14-2aebb977c18e", "reconciled": true, "completedAt": "2026-12-15T15:06:32.3374825+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.policy", "outputColumns": [{"name": "Policy_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Policy_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Policy_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Policy_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "10635ba9d065ab9066ff91cdf703c8d8b4b554f7a121e8583c9343cdd696517f", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Policy", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Policy_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Policy_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Policy_pkey", "filter": null, "unique": true, "columns": [{"name": "Policy_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "7c8c6f7f-88ff-1602-8429-a404d5f3f9f7", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Room class reference dimension with code and description.", "factPattern": null, "businessName": "Room Class", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.room_class.code.", "businessName": "Room Class Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.room_class.description.", "businessName": "Room Class Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "974de4d7-b382-4b4b-9b5a-60c4f35dc190", "reconciled": true, "completedAt": "2026-12-15T15:06:52.603069+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.room_class", "outputColumns": [{"name": "Room_Class_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Room_Class_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Room_Class_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Room_Class_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "64cc1309aea162251890da3a81391daa9105bf607f3356e47386e9125de338d1", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_RoomClass", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Room_Class_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Room_Class_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_RoomClass_pkey", "filter": null, "unique": true, "columns": [{"name": "Room_Class_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "8a021cb7-f0f5-676c-c915-2dfbf9b52c3c", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Route reference dimension with code and description.", "factPattern": null, "businessName": "Route", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.route.code.", "businessName": "Route Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.route.description.", "businessName": "Route Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "b1c16671-31ac-4bc6-b646-d5584aae3912", "reconciled": true, "completedAt": "2026-12-15T15:07:12.7974034+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.route", "outputColumns": [{"name": "Route_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Route_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Route_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Route_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "60feb9b1b14c2f20e5fa17ee9ba036d028772cd17d39fcbe436f585dd313f344", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Route", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Route_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Route_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Route_pkey", "filter": null, "unique": true, "columns": [{"name": "Route_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "70416f83-b7b4-aad7-c70a-905de867e4c6", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Student reference dimension with code and description.", "factPattern": null, "businessName": "Student", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.student.code.", "businessName": "Student Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.student.description.", "businessName": "Student Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "f08db7ff-a3b4-471a-9969-328f10e5f06e", "reconciled": true, "completedAt": "2026-12-15T15:07:32.9829726+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.student", "outputColumns": [{"name": "Student_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Student_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Student_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Student_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "19d7b773e2a633b4b573b2d6ea62483cc4c83ac3892192fb2b7ecd7563d7d674", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Student", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Student_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Student_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Student_pkey", "filter": null, "unique": true, "columns": [{"name": "Student_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "929d8025-0b76-2708-a131-81fb5e88b08b", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Subscriber reference dimension with code and description.", "factPattern": null, "businessName": "Subscriber", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.subscriber.code.", "businessName": "Subscriber Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.subscriber.description.", "businessName": "Subscriber Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "6d604fe1-5324-457a-b278-c0bdb3eb2b01", "reconciled": true, "completedAt": "2026-12-15T15:07:53.1672146+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.subscriber", "outputColumns": [{"name": "Subscriber_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Subscriber_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Subscriber_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Subscriber_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "4c466803409c0ad08e0fde2bfaea4ffaa7ba5f48ef67f9be0e7c0beb0c44be77", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Subscriber", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Subscriber_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Subscriber_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Subscriber_pkey", "filter": null, "unique": true, "columns": [{"name": "Subscriber_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "fc548d24-549a-5db6-29c6-eb9c5cbe02d4", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Supplier reference dimension with code and description.", "factPattern": null, "businessName": "Supplier", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.supplier.code.", "businessName": "Supplier Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.supplier.description.", "businessName": "Supplier Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "fba228c3-d8ec-41a4-be59-88ec70329d15", "reconciled": true, "completedAt": "2026-12-15T15:08:13.3857741+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.supplier", "outputColumns": [{"name": "Supplier_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Supplier_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Supplier_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Supplier_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "829cd720d4748ffb30fd0f3ae74836bd4689bc5b645f52a058355a59b00ed64b", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Supplier", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Supplier_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Supplier_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Supplier_pkey", "filter": null, "unique": true, "columns": [{"name": "Supplier_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "8daf6169-58d5-13bc-6522-552c8c744d35", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Tariff reference dimension with code and description.", "factPattern": null, "businessName": "Tariff", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.tariff.code.", "businessName": "Tariff Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.tariff.description.", "businessName": "Tariff Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "15b2ddfb-31df-42fa-b888-c020d434eaa7", "reconciled": true, "completedAt": "2026-12-15T15:08:33.5825952+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.tariff", "outputColumns": [{"name": "Tariff_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Tariff_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Tariff_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Tariff_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "b1aeeaba96b928c0be7ed67514b80364ef0456a91ec9b6b4dc87094ed0d66da8", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Tariff", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Tariff_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Tariff_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Tariff_pkey", "filter": null, "unique": true, "columns": [{"name": "Tariff_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "f896dfa3-dfe6-0957-da8c-ee13ad5e1c54", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Technician reference dimension with code and description.", "factPattern": null, "businessName": "Technician", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.technician.code.", "businessName": "Technician Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.technician.description.", "businessName": "Technician Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "d4486ee1-c14f-428c-8868-3f3f249e49d6", "reconciled": true, "completedAt": "2026-12-15T15:08:51.8032547+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.technician", "outputColumns": [{"name": "Technician_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Technician_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Technician_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Technician_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "b65dd41795054821c2a9177642ee51c70a2db9d5b63f6d42dab291fa1e717d93", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Technician", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Technician_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Technician_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Technician_pkey", "filter": null, "unique": true, "columns": [{"name": "Technician_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "05c6d84c-702c-0363-bac7-a33d2481e438", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Warehouse reference dimension with code and description.", "factPattern": null, "businessName": "Warehouse", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.warehouse.code.", "businessName": "Warehouse Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.warehouse.description.", "businessName": "Warehouse Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "0eb87728-fb42-4c2b-9c43-27b3dd49586d", "reconciled": true, "completedAt": "2026-12-15T15:09:11.9952061+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.warehouse", "outputColumns": [{"name": "Warehouse_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Warehouse_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Warehouse_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Warehouse_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "d59d22936774bb41a04d6394f757680ed29334dbd7422c9faae339df288714bc", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Warehouse", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Warehouse_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Warehouse_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Warehouse_pkey", "filter": null, "unique": true, "columns": [{"name": "Warehouse_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "c3003bb5-d2d5-160a-5a3b-5d8d4da68d75", "loadMode": "Full", "rowsRead": 3, "semantics": {"role": "Dimension", "grain": "one row per code", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Workshop reference dimension with code and description.", "factPattern": null, "businessName": "Workshop", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "code", "aggregation": "CountDistinct", "description": "Code is a Int32 identifier from multi_area.workshop.code.", "businessName": "Workshop Code", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "description", "aggregation": "None", "description": "Description is a String(max) text from multi_area.workshop.description.", "businessName": "Workshop Description", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["code"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "None; dimension used for grouping and labeling.", "preparation": "Use code as the primary key; keep description as attribute.", "refreshReason": "No change marker measured; full read is safe for a small reference table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "9651be94-f147-42c1-b05c-74380514306c", "reconciled": true, "completedAt": "2026-12-15T15:09:32.2947921+00:00", "rowsWritten": 3, "qualityScore": null, "rowsRejected": 0, "sourceObject": "multi_area.workshop", "outputColumns": [{"name": "Workshop_Code", "sources": ["source.code"], "nullable": false, "operations": ["rename code -> Workshop_Code", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Workshop_Description", "sources": ["source.description"], "nullable": true, "operations": ["rename description -> Workshop_Description", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "e6a93f42740f0965a048e9e531ea29599150535c55626c8a50af4ab61468d07a", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Workshop", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Workshop_Code", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Workshop_Description", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Workshop_pkey", "filter": null, "unique": true, "columns": [{"name": "Workshop_Code", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "f8f699b0-3c3c-6937-fb1b-f4a040830cef", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Posted telecom events. Each event number is a distinct posting. Amount is signed in USD.", "factPattern": null, "businessName": "Charge", "orphanPolicy": 0, "relationships": [{"members": [{"source": "network_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.network", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Network", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Network_Reference", "target": "Network_Code"}], "publishedTargetKey": "Network_Code", "publishedForeignKey": "Network_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "subscriber_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.subscriber", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Subscriber", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Subscriber_Reference", "target": "Subscriber_Code"}], "publishedTargetKey": "Subscriber_Code", "publishedForeignKey": "Subscriber_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "tariff_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.tariff", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Tariff", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Tariff_Reference", "target": "Tariff_Code"}], "publishedTargetKey": "Tariff_Code", "publishedForeignKey": "Tariff_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from multi_area.charge.event_no.", "businessName": "Charge Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "subscriber_ref", "aggregation": "None", "description": "Subscriber Ref is a candidate reference on Charge. Use the approved relationship for its target and cardinality.", "businessName": "Subscriber Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "network_ref", "aggregation": "None", "description": "Network Ref is a candidate reference on Charge. Use the approved relationship for its target and cardinality.", "businessName": "Network Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "tariff_ref", "aggregation": "None", "description": "Tariff Ref is a candidate reference on Charge. Use the approved relationship for its target and cardinality.", "businessName": "Tariff Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "posted_on", "aggregation": "None", "description": "Posted On is a DateTime temporal attribute of Charge.", "businessName": "Posted Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "None", "description": "Amount is a numeric measure at the grain of Charge.", "businessName": "Charge Amount (USD)", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum amount across rows; filter by posted_on or dimensions as needed. Do not sum across currencies (only USD present).", "preparation": "Use event_no as primary key; keep subscriber_ref, network_ref, tariff_ref as foreign keys; posted_on as date; amount as signed measure.", "refreshReason": "No change marker measured; full read is safe for a small fact table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "06369ad6-23c2-4a6f-837e-dc6f91281be3", "reconciled": true, "completedAt": "2026-12-15T15:09:52.9586847+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "multi_area.charge", "outputColumns": [{"name": "Charge_Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Charge_Event_Number", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Subscriber_Reference", "sources": ["source.subscriber_ref"], "nullable": true, "operations": ["rename subscriber_ref -> Subscriber_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Network_Reference", "sources": ["source.network_ref"], "nullable": true, "operations": ["rename network_ref -> Network_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Tariff_Reference", "sources": ["source.tariff_ref"], "nullable": true, "operations": ["rename tariff_ref -> Tariff_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Posted_Date", "sources": ["source.posted_on"], "nullable": true, "operations": ["rename posted_on -> Posted_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Charge_Amount_USD", "sources": ["source.amount"], "nullable": true, "operations": ["rename amount -> Charge_Amount_USD", "convert numeric -> Decimal(10,2)", "trim"], "canonicalType": "Decimal(10,2)"}], "packageSha256": "3ff0d29498a6abf38a86ee69ddb9bf683c4f7a1c0e994d99b6aee71f2be5aa4a", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Network", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Subscriber", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Tariff", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Charge", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Charge_Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Subscriber_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Network_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Tariff_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Posted_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Charge_Amount_USD", "type": "numeric(10,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 10, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "719b2808-340f-d706-79df-47c67aaa5513", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Posted claims events. Each event number is a distinct posting. Amount is signed in USD.", "factPattern": null, "businessName": "Claim", "orphanPolicy": 0, "relationships": [{"members": [{"source": "adjuster_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.adjuster", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Adjuster", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Adjuster_Reference", "target": "Adjuster_Code"}], "publishedTargetKey": "Adjuster_Code", "publishedForeignKey": "Adjuster_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "peril_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.peril", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Peril", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Peril_Reference", "target": "Peril_Code"}], "publishedTargetKey": "Peril_Code", "publishedForeignKey": "Peril_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "policy_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.policy", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Policy", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Policy_Reference", "target": "Policy_Code"}], "publishedTargetKey": "Policy_Code", "publishedForeignKey": "Policy_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from multi_area.claim.event_no.", "businessName": "Claim Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "policy_ref", "aggregation": "None", "description": "Policy Ref is a candidate reference on Claim. Use the approved relationship for its target and cardinality.", "businessName": "Policy Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "adjuster_ref", "aggregation": "None", "description": "Adjuster Ref is a candidate reference on Claim. Use the approved relationship for its target and cardinality.", "businessName": "Adjuster Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "peril_ref", "aggregation": "None", "description": "Peril Ref is a candidate reference on Claim. Use the approved relationship for its target and cardinality.", "businessName": "Peril Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "posted_on", "aggregation": "None", "description": "Posted On is a DateTime temporal attribute of Claim.", "businessName": "Posted Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "None", "description": "Amount is a numeric measure at the grain of Claim.", "businessName": "Claim Amount (USD)", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum amount across rows; filter by posted_on or dimensions as needed. Do not sum across currencies (only USD present).", "preparation": "Use event_no as primary key; keep policy_ref, adjuster_ref, peril_ref as foreign keys; posted_on as date; amount as signed measure.", "refreshReason": "No change marker measured; full read is safe for a small fact table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "544cef60-93ef-408a-8c53-8a9959ce1556", "reconciled": true, "completedAt": "2026-12-15T15:10:13.3519084+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "multi_area.claim", "outputColumns": [{"name": "Claim_Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Claim_Event_Number", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Policy_Reference", "sources": ["source.policy_ref"], "nullable": true, "operations": ["rename policy_ref -> Policy_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Adjuster_Reference", "sources": ["source.adjuster_ref"], "nullable": true, "operations": ["rename adjuster_ref -> Adjuster_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Peril_Reference", "sources": ["source.peril_ref"], "nullable": true, "operations": ["rename peril_ref -> Peril_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Posted_Date", "sources": ["source.posted_on"], "nullable": true, "operations": ["rename posted_on -> Posted_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Claim_Amount_USD", "sources": ["source.amount"], "nullable": true, "operations": ["rename amount -> Claim_Amount_USD", "convert numeric -> Decimal(10,2)", "trim"], "canonicalType": "Decimal(10,2)"}], "packageSha256": "ca5ca09b7d444aa920b8a1f3b5c814b0b200eb927ffa0620f6d0c9126f9cd1f7", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Adjuster", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Peril", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Policy", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Claim", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Claim_Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Policy_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Adjuster_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Peril_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Posted_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Claim_Amount_USD", "type": "numeric(10,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 10, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "38c1a300-23e8-8a8d-41ef-a9b1b1a84bb9", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Posted payroll events. Each event number is a distinct posting. Amount is signed in USD.", "factPattern": null, "businessName": "Earning", "orphanPolicy": 0, "relationships": [{"members": [{"source": "department_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.department", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Department", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Department_Reference", "target": "Department_Code"}], "publishedTargetKey": "Department_Code", "publishedForeignKey": "Department_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "employee_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.employee", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Employee", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Employee_Reference", "target": "Employee_Code"}], "publishedTargetKey": "Employee_Code", "publishedForeignKey": "Employee_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "grade_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.grade", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Grade", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Grade_Reference", "target": "Grade_Code"}], "publishedTargetKey": "Grade_Code", "publishedForeignKey": "Grade_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from multi_area.earning.event_no.", "businessName": "Earning Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "employee_ref", "aggregation": "None", "description": "Employee Ref is a candidate reference on Earning. Use the approved relationship for its target and cardinality.", "businessName": "Employee Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "department_ref", "aggregation": "None", "description": "Department Ref is a candidate reference on Earning. Use the approved relationship for its target and cardinality.", "businessName": "Department Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "grade_ref", "aggregation": "None", "description": "Grade Ref is a candidate reference on Earning. Use the approved relationship for its target and cardinality.", "businessName": "Grade Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "posted_on", "aggregation": "None", "description": "Posted On is a DateTime temporal attribute of Earning.", "businessName": "Posted Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "None", "description": "Amount is a numeric measure at the grain of Earning.", "businessName": "Earning Amount (USD)", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum amount across rows; filter by posted_on or dimensions as needed. Do not sum across currencies (only USD present).", "preparation": "Use event_no as primary key; keep employee_ref, department_ref, grade_ref as foreign keys; posted_on as date; amount as signed measure.", "refreshReason": "No change marker measured; full read is safe for a small fact table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "08924e50-95b9-4dfa-8d00-0db5e58aa5b0", "reconciled": true, "completedAt": "2026-12-15T15:10:33.8715441+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "multi_area.earning", "outputColumns": [{"name": "Earning_Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Earning_Event_Number", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Employee_Reference", "sources": ["source.employee_ref"], "nullable": true, "operations": ["rename employee_ref -> Employee_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Department_Reference", "sources": ["source.department_ref"], "nullable": true, "operations": ["rename department_ref -> Department_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Grade_Reference", "sources": ["source.grade_ref"], "nullable": true, "operations": ["rename grade_ref -> Grade_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Posted_Date", "sources": ["source.posted_on"], "nullable": true, "operations": ["rename posted_on -> Posted_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Earning_Amount_USD", "sources": ["source.amount"], "nullable": true, "operations": ["rename amount -> Earning_Amount_USD", "convert numeric -> Decimal(10,2)", "trim"], "canonicalType": "Decimal(10,2)"}], "packageSha256": "cdbabdcbe07a79b6db8294f3b16b2b007ff8582199e1b8c89b4efa55ee270395", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Department", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Employee", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Grade", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Earning", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Earning_Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Employee_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Department_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Grade_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Posted_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Earning_Amount_USD", "type": "numeric(10,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 10, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "ef11a802-9157-752c-7c64-306b3a6882b3", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Posted purchasing events. Each event number is a distinct posting. Amount is signed in USD.", "factPattern": null, "businessName": "Purchase", "orphanPolicy": 0, "relationships": [{"members": [{"source": "commodity_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.commodity", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Commodity", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Commodity_Reference", "target": "Commodity_Code"}], "publishedTargetKey": "Commodity_Code", "publishedForeignKey": "Commodity_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "supplier_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.supplier", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Supplier", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Supplier_Reference", "target": "Supplier_Code"}], "publishedTargetKey": "Supplier_Code", "publishedForeignKey": "Supplier_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "warehouse_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.warehouse", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Warehouse", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Warehouse_Reference", "target": "Warehouse_Code"}], "publishedTargetKey": "Warehouse_Code", "publishedForeignKey": "Warehouse_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from multi_area.purchase.event_no.", "businessName": "Purchase Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "supplier_ref", "aggregation": "None", "description": "Supplier Ref is a candidate reference on Purchase. Use the approved relationship for its target and cardinality.", "businessName": "Supplier Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "warehouse_ref", "aggregation": "None", "description": "Warehouse Ref is a candidate reference on Purchase. Use the approved relationship for its target and cardinality.", "businessName": "Warehouse Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "commodity_ref", "aggregation": "None", "description": "Commodity Ref is a candidate reference on Purchase. Use the approved relationship for its target and cardinality.", "businessName": "Commodity Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "posted_on", "aggregation": "None", "description": "Posted On is a DateTime temporal attribute of Purchase.", "businessName": "Posted Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "None", "description": "Amount is a numeric measure at the grain of Purchase.", "businessName": "Purchase Amount (USD)", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum amount across rows; filter by posted_on or dimensions as needed. Do not sum across currencies (only USD present).", "preparation": "Use event_no as primary key; keep supplier_ref, warehouse_ref, commodity_ref as foreign keys; posted_on as date; amount as signed measure.", "refreshReason": "No change marker measured; full read is safe for a small fact table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "41dc5edb-be62-4a45-9e20-a0c1bf7f75f5", "reconciled": true, "completedAt": "2026-12-15T15:10:54.2330437+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "multi_area.purchase", "outputColumns": [{"name": "Purchase_Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Purchase_Event_Number", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Supplier_Reference", "sources": ["source.supplier_ref"], "nullable": true, "operations": ["rename supplier_ref -> Supplier_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Warehouse_Reference", "sources": ["source.warehouse_ref"], "nullable": true, "operations": ["rename warehouse_ref -> Warehouse_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Commodity_Reference", "sources": ["source.commodity_ref"], "nullable": true, "operations": ["rename commodity_ref -> Commodity_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Posted_Date", "sources": ["source.posted_on"], "nullable": true, "operations": ["rename posted_on -> Posted_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Purchase_Amount_USD", "sources": ["source.amount"], "nullable": true, "operations": ["rename amount -> Purchase_Amount_USD", "convert numeric -> Decimal(10,2)", "trim"], "canonicalType": "Decimal(10,2)"}], "packageSha256": "42aaec00de51643a13dd85d1dac0e133e31222ccc3a2551d47366a7d1ee7c607", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Commodity", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Supplier", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Warehouse", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Purchase", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Purchase_Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Supplier_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Warehouse_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Commodity_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Posted_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Purchase_Amount_USD", "type": "numeric(10,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 10, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "c7b9dba3-3e15-8ce8-c850-134a4dbea308", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Posted maintenance events. Each event number is a distinct posting. Amount is signed in USD.", "factPattern": null, "businessName": "Service", "orphanPolicy": 0, "relationships": [{"members": [{"source": "asset_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.asset", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Asset", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Asset_Reference", "target": "Asset_Code"}], "publishedTargetKey": "Asset_Code", "publishedForeignKey": "Asset_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "technician_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.technician", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Technician", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Technician_Reference", "target": "Technician_Code"}], "publishedTargetKey": "Technician_Code", "publishedForeignKey": "Technician_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "workshop_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.workshop", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Workshop", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Workshop_Reference", "target": "Workshop_Code"}], "publishedTargetKey": "Workshop_Code", "publishedForeignKey": "Workshop_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from multi_area.service.event_no.", "businessName": "Service Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "asset_ref", "aggregation": "None", "description": "Asset Ref is a candidate reference on Service. Use the approved relationship for its target and cardinality.", "businessName": "Asset Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "technician_ref", "aggregation": "None", "description": "Technician Ref is a candidate reference on Service. Use the approved relationship for its target and cardinality.", "businessName": "Technician Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "workshop_ref", "aggregation": "None", "description": "Workshop Ref is a candidate reference on Service. Use the approved relationship for its target and cardinality.", "businessName": "Workshop Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "posted_on", "aggregation": "None", "description": "Posted On is a DateTime temporal attribute of Service.", "businessName": "Posted Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "None", "description": "Amount is a numeric measure at the grain of Service.", "businessName": "Service Amount (USD)", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum amount across rows; filter by posted_on or dimensions as needed. Do not sum across currencies (only USD present).", "preparation": "Use event_no as primary key; keep asset_ref, technician_ref, workshop_ref as foreign keys; posted_on as date; amount as signed measure.", "refreshReason": "No change marker measured; full read is safe for a small fact table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "3167d5a9-9b70-4ebd-9e35-a0a70312a20a", "reconciled": true, "completedAt": "2026-12-15T15:11:12.5274612+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "multi_area.service", "outputColumns": [{"name": "Service_Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Service_Event_Number", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Asset_Reference", "sources": ["source.asset_ref"], "nullable": true, "operations": ["rename asset_ref -> Asset_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Technician_Reference", "sources": ["source.technician_ref"], "nullable": true, "operations": ["rename technician_ref -> Technician_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Workshop_Reference", "sources": ["source.workshop_ref"], "nullable": true, "operations": ["rename workshop_ref -> Workshop_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Posted_Date", "sources": ["source.posted_on"], "nullable": true, "operations": ["rename posted_on -> Posted_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Service_Amount_USD", "sources": ["source.amount"], "nullable": true, "operations": ["rename amount -> Service_Amount_USD", "convert numeric -> Decimal(10,2)", "trim"], "canonicalType": "Decimal(10,2)"}], "packageSha256": "bfb59242075846a3f4a6ea0763e3d4f6f8df904f9074f8ebc804bd10304ad8e3", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Asset", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Technician", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Workshop", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Service", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Service_Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Asset_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Technician_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Workshop_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Posted_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Service_Amount_USD", "type": "numeric(10,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 10, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "edba1154-43c9-a24e-641b-3bcf82038d1e", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Posted transport events. Each event number is a distinct posting. Amount is signed in USD.", "factPattern": null, "businessName": "Shipment", "orphanPolicy": 0, "relationships": [{"members": [{"source": "carrier_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.carrier", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Carrier", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Carrier_Reference", "target": "Carrier_Code"}], "publishedTargetKey": "Carrier_Code", "publishedForeignKey": "Carrier_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "depot_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.depot", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Depot", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Depot_Reference", "target": "Depot_Code"}], "publishedTargetKey": "Depot_Code", "publishedForeignKey": "Depot_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "route_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.route", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Route", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Route_Reference", "target": "Route_Code"}], "publishedTargetKey": "Route_Code", "publishedForeignKey": "Route_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from multi_area.shipment.event_no.", "businessName": "Shipment Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "carrier_ref", "aggregation": "None", "description": "Carrier Ref is a candidate reference on Shipment. Use the approved relationship for its target and cardinality.", "businessName": "Carrier Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "depot_ref", "aggregation": "None", "description": "Depot Ref is a candidate reference on Shipment. Use the approved relationship for its target and cardinality.", "businessName": "Depot Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "route_ref", "aggregation": "None", "description": "Route Ref is a candidate reference on Shipment. Use the approved relationship for its target and cardinality.", "businessName": "Route Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "posted_on", "aggregation": "None", "description": "Posted On is a DateTime temporal attribute of Shipment.", "businessName": "Posted Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "None", "description": "Amount is a numeric measure at the grain of Shipment.", "businessName": "Shipment Amount (USD)", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum amount across rows; filter by posted_on or dimensions as needed. Do not sum across currencies (only USD present).", "preparation": "Use event_no as primary key; keep carrier_ref, depot_ref, route_ref as foreign keys; posted_on as date; amount as signed measure.", "refreshReason": "No change marker measured; full read is safe for a small fact table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "460a5293-e898-4443-9b13-aad9db82ee05", "reconciled": true, "completedAt": "2026-12-15T15:11:33.1048867+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "multi_area.shipment", "outputColumns": [{"name": "Shipment_Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Shipment_Event_Number", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Carrier_Reference", "sources": ["source.carrier_ref"], "nullable": true, "operations": ["rename carrier_ref -> Carrier_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Depot_Reference", "sources": ["source.depot_ref"], "nullable": true, "operations": ["rename depot_ref -> Depot_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Route_Reference", "sources": ["source.route_ref"], "nullable": true, "operations": ["rename route_ref -> Route_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Posted_Date", "sources": ["source.posted_on"], "nullable": true, "operations": ["rename posted_on -> Posted_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Shipment_Amount_USD", "sources": ["source.amount"], "nullable": true, "operations": ["rename amount -> Shipment_Amount_USD", "convert numeric -> Decimal(10,2)", "trim"], "canonicalType": "Decimal(10,2)"}], "packageSha256": "95a9465880071164bdff5c005925bc2eaeecc266fc786ef7c655e7f07df17a3f", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Carrier", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Depot", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Route", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Shipment", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Shipment_Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Carrier_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Depot_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Route_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Posted_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Shipment_Amount_USD", "type": "numeric(10,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 10, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "d58090fe-134d-61c4-d87f-b0c5f75b5519", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Posted hospitality events. Each event number is a distinct posting. Amount is signed in USD.", "factPattern": null, "businessName": "Stay", "orphanPolicy": 0, "relationships": [{"members": [{"source": "booking_channel_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.booking_channel", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_BookingChannel", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Booking_Channel_Reference", "target": "Booking_Channel_Code"}], "publishedTargetKey": "Booking_Channel_Code", "publishedForeignKey": "Booking_Channel_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "hotel_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.hotel", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Hotel", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Hotel_Reference", "target": "Hotel_Code"}], "publishedTargetKey": "Hotel_Code", "publishedForeignKey": "Hotel_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "room_class_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.room_class", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_RoomClass", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Room_Class_Reference", "target": "Room_Class_Code"}], "publishedTargetKey": "Room_Class_Code", "publishedForeignKey": "Room_Class_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from multi_area.stay.event_no.", "businessName": "Stay Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "hotel_ref", "aggregation": "None", "description": "Hotel Ref is a candidate reference on Stay. Use the approved relationship for its target and cardinality.", "businessName": "Hotel Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "room_class_ref", "aggregation": "None", "description": "Room Class Ref is a candidate reference on Stay. Use the approved relationship for its target and cardinality.", "businessName": "Room Class Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "booking_channel_ref", "aggregation": "None", "description": "Booking Channel Ref is a candidate reference on Stay. Use the approved relationship for its target and cardinality.", "businessName": "Booking Channel Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "posted_on", "aggregation": "None", "description": "Posted On is a DateTime temporal attribute of Stay.", "businessName": "Posted Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "None", "description": "Amount is a numeric measure at the grain of Stay.", "businessName": "Stay Amount (USD)", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum amount across rows; filter by posted_on or dimensions as needed. Do not sum across currencies (only USD present).", "preparation": "Use event_no as primary key; keep hotel_ref, room_class_ref, booking_channel_ref as foreign keys; posted_on as date; amount as signed measure.", "refreshReason": "No change marker measured; full read is safe for a small fact table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "7903e126-1014-4406-ab69-3a6e813e7b0f", "reconciled": true, "completedAt": "2026-12-15T15:11:53.587985+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "multi_area.stay", "outputColumns": [{"name": "Stay_Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Stay_Event_Number", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Hotel_Reference", "sources": ["source.hotel_ref"], "nullable": true, "operations": ["rename hotel_ref -> Hotel_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Room_Class_Reference", "sources": ["source.room_class_ref"], "nullable": true, "operations": ["rename room_class_ref -> Room_Class_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Booking_Channel_Reference", "sources": ["source.booking_channel_ref"], "nullable": true, "operations": ["rename booking_channel_ref -> Booking_Channel_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Posted_Date", "sources": ["source.posted_on"], "nullable": true, "operations": ["rename posted_on -> Posted_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Stay_Amount_USD", "sources": ["source.amount"], "nullable": true, "operations": ["rename amount -> Stay_Amount_USD", "convert numeric -> Decimal(10,2)", "trim"], "canonicalType": "Decimal(10,2)"}], "packageSha256": "38a84e21807259d3dd3830d31d1a11bb56f424c917377527090a482f53215683", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Booking Channel", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Hotel", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Room Class", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Stay", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Stay_Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Hotel_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Room_Class_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Booking_Channel_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Posted_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Stay_Amount_USD", "type": "numeric(10,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 10, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "d3ff47fd-6d71-693e-a04b-a0a672709023", "loadMode": "Full", "rowsRead": 5, "semantics": {"role": "Fact", "grain": "one row per event_no", "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "catalogNote": null, "description": "Posted education events. Each event number is a distinct posting. Amount is signed in USD.", "factPattern": null, "businessName": "Tuition", "orphanPolicy": 0, "relationships": [{"members": [{"source": "campus_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.campus", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Campus", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Campus_Reference", "target": "Campus_Code"}], "publishedTargetKey": "Campus_Code", "publishedForeignKey": "Campus_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "course_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.course", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Course", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Course_Reference", "target": "Course_Code"}], "publishedTargetKey": "Course_Code", "publishedForeignKey": "Course_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "student_ref", "target": "code"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 5, "targetSource": "multi_area.student", "matchedDistinct": 3, "publishedTarget": "wh_domains32.Dim_Student", "comparedDistinct": 3, "completeEvidence": true, "destinationMembers": [{"source": "Student_Reference", "target": "Student_Code"}], "publishedTargetKey": "Student_Code", "publishedForeignKey": "Student_Reference", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "event_no", "aggregation": "CountDistinct", "description": "Event No is a Int32 identifier from multi_area.tuition.event_no.", "businessName": "Tuition Event Number", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "student_ref", "aggregation": "None", "description": "Student Ref is a candidate reference on Tuition. Use the approved relationship for its target and cardinality.", "businessName": "Student Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "course_ref", "aggregation": "None", "description": "Course Ref is a candidate reference on Tuition. Use the approved relationship for its target and cardinality.", "businessName": "Course Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "campus_ref", "aggregation": "None", "description": "Campus Ref is a candidate reference on Tuition. Use the approved relationship for its target and cardinality.", "businessName": "Campus Reference", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "posted_on", "aggregation": "None", "description": "Posted On is a DateTime temporal attribute of Tuition.", "businessName": "Posted Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "amount", "aggregation": "None", "description": "Amount is a numeric measure at the grain of Tuition.", "businessName": "Tuition Amount (USD)", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["event_no"], "descriptionSource": "Catalog", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum amount across rows; filter by posted_on or dimensions as needed. Do not sum across currencies (only USD present).", "preparation": "Use event_no as primary key; keep student_ref, course_ref, campus_ref as foreign keys; posted_on as date; amount as signed measure.", "refreshReason": "No change marker measured; full read is safe for a small fact table."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "7a57b08d-1679-437a-9b11-064b1e9af7a9", "reconciled": true, "completedAt": "2026-12-15T15:12:13.9185017+00:00", "rowsWritten": 5, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "multi_area.tuition", "outputColumns": [{"name": "Tuition_Event_Number", "sources": ["source.event_no"], "nullable": false, "operations": ["rename event_no -> Tuition_Event_Number", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Student_Reference", "sources": ["source.student_ref"], "nullable": true, "operations": ["rename student_ref -> Student_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Course_Reference", "sources": ["source.course_ref"], "nullable": true, "operations": ["rename course_ref -> Course_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Campus_Reference", "sources": ["source.campus_ref"], "nullable": true, "operations": ["rename campus_ref -> Campus_Reference", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Posted_Date", "sources": ["source.posted_on"], "nullable": true, "operations": ["rename posted_on -> Posted_Date", "convert date -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Tuition_Amount_USD", "sources": ["source.amount"], "nullable": true, "operations": ["rename amount -> Tuition_Amount_USD", "convert numeric -> Decimal(10,2)", "trim"], "canonicalType": "Decimal(10,2)"}], "packageSha256": "cc5073d2f6bf2d1a4c0f28141a19040ca5e5f0f8a610fcad97237715fe5cc819", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Campus", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Course", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Student", "failed": 0, "passed": true, "checked": 5, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Tuition", "destinationSchema": "wh_domains32", "destinationCatalog": {"columns": [{"name": "Tuition_Event_Number", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Student_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Course_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Campus_Reference", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Posted_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Tuition_Amount_USD", "type": "numeric(10,2)", "scale": 2, "nullable": true, "maxLength": -1, "precision": 10, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}], "modelId": "637a375c-ebf3-4a6b-be2d-c503c4ef813f", "executionId": "e578a571-0186-4b0e-8be4-bc83f74fd3f8", "validatedAt": "2026-12-15T15:12:35.9027257+00:00", "publicationId": "e578a571-0186-4b0e-8be4-bc83f74fd3f8", "contractVersion": 1, "referenceChecks": [{"source": "wh_domains32.Fact_Charge", "target": "wh_domains32.Dim_Network", "members": [{"source": "Network_Reference", "target": "Network_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Charge", "target": "wh_domains32.Dim_Subscriber", "members": [{"source": "Subscriber_Reference", "target": "Subscriber_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Charge", "target": "wh_domains32.Dim_Tariff", "members": [{"source": "Tariff_Reference", "target": "Tariff_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Claim", "target": "wh_domains32.Dim_Adjuster", "members": [{"source": "Adjuster_Reference", "target": "Adjuster_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Claim", "target": "wh_domains32.Dim_Peril", "members": [{"source": "Peril_Reference", "target": "Peril_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Claim", "target": "wh_domains32.Dim_Policy", "members": [{"source": "Policy_Reference", "target": "Policy_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Earning", "target": "wh_domains32.Dim_Department", "members": [{"source": "Department_Reference", "target": "Department_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Earning", "target": "wh_domains32.Dim_Employee", "members": [{"source": "Employee_Reference", "target": "Employee_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Earning", "target": "wh_domains32.Dim_Grade", "members": [{"source": "Grade_Reference", "target": "Grade_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Purchase", "target": "wh_domains32.Dim_Commodity", "members": [{"source": "Commodity_Reference", "target": "Commodity_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Purchase", "target": "wh_domains32.Dim_Supplier", "members": [{"source": "Supplier_Reference", "target": "Supplier_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Purchase", "target": "wh_domains32.Dim_Warehouse", "members": [{"source": "Warehouse_Reference", "target": "Warehouse_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Service", "target": "wh_domains32.Dim_Asset", "members": [{"source": "Asset_Reference", "target": "Asset_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Service", "target": "wh_domains32.Dim_Technician", "members": [{"source": "Technician_Reference", "target": "Technician_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Service", "target": "wh_domains32.Dim_Workshop", "members": [{"source": "Workshop_Reference", "target": "Workshop_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Shipment", "target": "wh_domains32.Dim_Carrier", "members": [{"source": "Carrier_Reference", "target": "Carrier_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Shipment", "target": "wh_domains32.Dim_Depot", "members": [{"source": "Depot_Reference", "target": "Depot_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Shipment", "target": "wh_domains32.Dim_Route", "members": [{"source": "Route_Reference", "target": "Route_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Stay", "target": "wh_domains32.Dim_BookingChannel", "members": [{"source": "Booking_Channel_Reference", "target": "Booking_Channel_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Stay", "target": "wh_domains32.Dim_Hotel", "members": [{"source": "Hotel_Reference", "target": "Hotel_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Stay", "target": "wh_domains32.Dim_RoomClass", "members": [{"source": "Room_Class_Reference", "target": "Room_Class_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Tuition", "target": "wh_domains32.Dim_Campus", "members": [{"source": "Campus_Reference", "target": "Campus_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Tuition", "target": "wh_domains32.Dim_Course", "members": [{"source": "Course_Reference", "target": "Course_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}, {"source": "wh_domains32.Fact_Tuition", "target": "wh_domains32.Dim_Student", "members": [{"source": "Student_Reference", "target": "Student_Code"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 3, "comparedRows": 5, "distinctKeys": 3}]}
\.


--
-- Data for Name: Agg_OrderLines; Type: TABLE DATA; Schema: wh_nw_aggregates; Owner: -
--

COPY wh_nw_aggregates."Agg_OrderLines" ("Order_ID", "Product_ID", "Sum_Quantity", "Row_Count") FROM stdin;
10248	11	12	1
10248	42	10	1
10248	72	5	1
10249	14	9	1
10249	51	40	1
10250	41	10	1
10250	51	35	1
10250	65	15	1
10251	22	6	1
10251	57	15	1
10251	65	20	1
10252	20	40	1
10252	33	25	1
10252	60	40	1
10253	31	20	1
10253	39	42	1
10253	49	40	1
10254	24	15	1
10254	55	21	1
10254	74	21	1
10255	2	20	1
10255	16	35	1
10255	36	25	1
10255	59	30	1
10256	53	15	1
10256	77	12	1
10257	27	25	1
10257	39	6	1
10257	77	15	1
10258	2	50	1
10258	5	65	1
10258	32	6	1
10259	21	10	1
10259	37	1	1
10260	41	16	1
10260	57	50	1
10260	62	15	1
10260	70	21	1
10261	21	20	1
10261	35	20	1
10262	5	12	1
10262	7	15	1
10262	56	2	1
10263	16	60	1
10263	24	28	1
10263	30	60	1
10263	74	36	1
10264	2	35	1
10264	41	25	1
10265	17	30	1
10265	70	20	1
10266	12	12	1
10267	40	50	1
10267	59	70	1
10267	76	15	1
10268	29	10	1
10268	72	4	1
10269	33	60	1
10269	72	20	1
10270	36	30	1
10270	43	25	1
10271	33	24	1
10272	20	6	1
10272	31	40	1
10272	72	24	1
10273	10	24	1
10273	31	15	1
10273	33	20	1
10273	40	60	1
10273	76	33	1
10274	71	20	1
10274	72	7	1
10275	24	12	1
10275	59	6	1
10276	10	15	1
10276	13	10	1
10277	28	20	1
10277	62	12	1
10278	44	16	1
10278	59	15	1
10278	63	8	1
10278	73	25	1
10279	17	15	1
10280	24	12	1
10280	55	20	1
10280	75	30	1
10281	19	1	1
10281	24	6	1
10281	35	4	1
10282	30	6	1
10282	57	2	1
10283	15	20	1
10283	19	18	1
10283	60	35	1
10283	72	3	1
10284	27	15	1
10284	44	21	1
10284	60	20	1
10284	67	5	1
10285	1	45	1
10285	40	40	1
10285	53	36	1
10286	35	100	1
10286	62	40	1
10287	16	40	1
10287	34	20	1
10287	46	15	1
10288	54	10	1
10288	68	3	1
10289	3	30	1
10289	64	9	1
10290	5	20	1
10290	29	15	1
10290	49	15	1
10290	77	10	1
10291	13	20	1
10291	44	24	1
10291	51	2	1
10292	20	20	1
10293	18	12	1
10293	24	10	1
10293	63	5	1
10293	75	6	1
10294	1	18	1
10294	17	15	1
10294	43	15	1
10294	60	21	1
10294	75	6	1
10295	56	4	1
10296	11	12	1
10296	16	30	1
10296	69	15	1
10297	39	60	1
10297	72	20	1
10298	2	40	1
10298	36	40	1
10298	59	30	1
10298	62	15	1
10299	19	15	1
10299	70	20	1
10300	66	30	1
10300	68	20	1
10301	40	10	1
10301	56	20	1
10302	17	40	1
10302	28	28	1
10302	43	12	1
10303	40	40	1
10303	65	30	1
10303	68	15	1
10304	49	30	1
10304	59	10	1
10304	71	2	1
10305	18	25	1
10305	29	25	1
10305	39	30	1
10306	30	10	1
10306	53	10	1
10306	54	5	1
10307	62	10	1
10307	68	3	1
10308	69	1	1
10308	70	5	1
10309	4	20	1
10309	6	30	1
10309	42	2	1
10309	43	20	1
10309	71	3	1
10310	16	10	1
10310	62	5	1
10311	42	6	1
10311	69	7	1
10312	28	4	1
10312	43	24	1
10312	53	20	1
10312	75	10	1
10313	36	12	1
10314	32	40	1
10314	58	30	1
10314	62	25	1
10315	34	14	1
10315	70	30	1
10316	41	10	1
10316	62	70	1
10317	1	20	1
10318	41	20	1
10318	76	6	1
10319	17	8	1
10319	28	14	1
10319	76	30	1
10320	71	30	1
10321	35	10	1
10322	52	20	1
10323	15	5	1
10323	25	4	1
10323	39	4	1
10324	16	21	1
10324	35	70	1
10324	46	30	1
10324	59	40	1
10324	63	80	1
10325	6	6	1
10325	13	12	1
10325	14	9	1
10325	31	4	1
10325	72	40	1
10326	4	24	1
10326	57	16	1
10326	75	50	1
10327	2	25	1
10327	11	50	1
10327	30	35	1
10327	58	30	1
10328	59	9	1
10328	65	40	1
10328	68	10	1
10329	19	10	1
10329	30	8	1
10329	38	20	1
10329	56	12	1
10330	26	50	1
10330	72	25	1
10331	54	15	1
10332	18	40	1
10332	42	10	1
10332	47	16	1
10333	14	10	1
10333	21	10	1
10333	71	40	1
10334	52	8	1
10334	68	10	1
10335	2	7	1
10335	31	25	1
10335	32	6	1
10335	51	48	1
10336	4	18	1
10337	23	40	1
10337	26	24	1
10337	36	20	1
10337	37	28	1
10337	72	25	1
10338	17	20	1
10338	30	15	1
10339	4	10	1
10339	17	70	1
10339	62	28	1
10340	18	20	1
10340	41	12	1
10340	43	40	1
10341	33	8	1
10341	59	9	1
10342	2	24	1
10342	31	56	1
10342	36	40	1
10342	55	40	1
10343	64	50	1
10343	68	4	1
10343	76	15	1
10344	4	35	1
10344	8	70	1
10345	8	70	1
10345	19	80	1
10345	42	9	1
10346	17	36	1
10346	56	20	1
10347	25	10	1
10347	39	50	1
10347	40	4	1
10347	75	6	1
\.


--
-- Data for Name: Agg_OrdersMonthly; Type: TABLE DATA; Schema: wh_nw_aggregates; Owner: -
--

COPY wh_nw_aggregates."Agg_OrdersMonthly" ("Customer_ID", "Month", "Row_Count") FROM stdin;
VINET	2016-07-01	1
TOMSP	2016-07-01	1
HANAR	2016-07-01	2
VICTE	2016-07-01	1
SUPRD	2016-07-01	1
CHOPS	2016-07-01	1
RICSU	2016-07-01	1
WELLI	2016-07-01	1
HILAA	2016-07-01	1
ERNSH	2016-07-01	2
CENTC	2016-07-01	1
OTTIK	2016-07-01	1
QUEDE	2016-07-01	1
RATTC	2016-07-01	1
FOLKO	2016-07-01	1
BLONP	2016-07-01	1
WARTH	2016-07-01	1
FRANK	2016-07-01	1
GROSR	2016-07-01	1
WHITC	2016-07-01	1
WARTH	2016-08-01	1
SPLIR	2016-08-01	1
RATTC	2016-08-01	2
QUICK	2016-08-01	3
VINET	2016-08-01	1
MAGAA	2016-08-01	1
TORTU	2016-08-01	2
MORGK	2016-08-01	1
BERGS	2016-08-01	2
LEHMS	2016-08-01	2
ROMEY	2016-08-01	2
LILAS	2016-08-01	1
RICAR	2016-08-01	1
REGGC	2016-08-01	1
BSBEV	2016-08-01	1
COMMI	2016-08-01	1
QUEDE	2016-08-01	1
TRADH	2016-08-01	1
VINET	2016-09-01	1
LILAS	2016-09-01	1
BLONP	2016-09-01	1
HUNGO	2016-09-01	2
RICAR	2016-09-01	1
MAGAA	2016-09-01	1
WANDK	2016-09-01	2
SUPRD	2016-09-01	1
GODOS	2016-09-01	1
TORTU	2016-09-01	1
OLDWO	2016-09-01	1
ROMEY	2016-09-01	1
LONEP	2016-09-01	2
ANATR	2016-09-01	1
THEBI	2016-09-01	1
DUMON	2016-09-01	1
QUICK	2016-09-01	1
RATTC	2016-09-01	2
ISLAT	2016-09-01	1
ISLAT	2016-10-01	2
TORTU	2016-10-01	1
WARTH	2016-10-01	2
PERIC	2016-10-01	1
KOENE	2016-10-01	2
SAVEA	2016-10-01	1
BOLID	2016-10-01	1
FOLKO	2016-10-01	1
FURIB	2016-10-01	1
SPLIR	2016-10-01	1
LILAS	2016-10-01	1
BONAP	2016-10-01	2
MEREP	2016-10-01	2
VICTE	2016-10-01	1
HUNGO	2016-10-01	1
PRINI	2016-10-01	1
FRANK	2016-10-01	2
OLDWO	2016-10-01	1
SIMOB	2016-10-01	1
LEHMS	2016-10-01	1
WHITC	2016-11-01	1
QUICK	2016-11-01	1
RATTC	2016-11-01	1
FAMIA	2016-11-01	1
\.


--
-- Data for Name: Dim_Customers; Type: TABLE DATA; Schema: wh_nw_aggregates; Owner: -
--

COPY wh_nw_aggregates."Dim_Customers" ("Customer_ID", "Company_Name", "Country") FROM stdin;
ALFKI	Alfreds Futterkiste	Germany
ANATR	Ana Trujillo Emparedados y helados	Mexico
ANTON	Antonio Moreno Taquería	Mexico
AROUT	Around the Horn	UK
BERGS	Berglunds snabbköp	Sweden
BLAUS	Blauer See Delikatessen	Germany
BLONP	Blondesddsl père et fils	France
BOLID	Bólido Comidas preparadas	Spain
BONAP	Bon app'	France
BOTTM	Bottom-Dollar Markets	Canada
BSBEV	B's Beverages	UK
CACTU	Cactus Comidas para llevar	Argentina
CENTC	Centro comercial Moctezuma	Mexico
CHOPS	Chop-suey Chinese	Switzerland
COMMI	Comércio Mineiro	Brazil
CONSH	Consolidated Holdings	UK
DRACD	Drachenblut Delikatessen	Germany
DUMON	Du monde entier	France
EASTC	Eastern Connection	UK
ERNSH	Ernst Handel	Austria
FAMIA	Familia Arquibaldo	Brazil
FISSA	FISSA Fabrica Inter. Salchichas S.A.	Spain
FOLIG	Folies gourmandes	France
FOLKO	Folk och fä HB	Sweden
FRANK	Frankenversand	Germany
FRANR	France restauration	France
FRANS	Franchi S.p.A.	Italy
FURIB	Furia Bacalhau e Frutos do Mar	Portugal
GALED	Galería del gastrónomo	Spain
GODOS	Godos Cocina Típica	Spain
GOURL	Gourmet Lanchonetes	Brazil
GREAL	Great Lakes Food Market	USA
GROSR	GROSELLA-Restaurante	Venezuela
HANAR	Hanari Carnes	Brazil
HILAA	HILARION-Abastos	Venezuela
HUNGC	Hungry Coyote Import Store	USA
HUNGO	Hungry Owl All-Night Grocers	Ireland
ISLAT	Island Trading	UK
KOENE	Königlich Essen	Germany
LACOR	La corne d'abondance	France
LAMAI	La maison d'Asie	France
LAUGB	Laughing Bacchus Wine Cellars	Canada
LAZYK	Lazy K Kountry Store	USA
LEHMS	Lehmanns Marktstand	Germany
LETSS	Let's Stop N Shop	USA
LILAS	LILA-Supermercado	Venezuela
LINOD	LINO-Delicateses	Venezuela
LONEP	Lonesome Pine Restaurant	USA
MAGAA	Magazzini Alimentari Riuniti	Italy
MAISD	Maison Dewey	Belgium
MEREP	Mère Paillarde	Canada
MORGK	Morgenstern Gesundkost	Germany
NORTS	North/South	UK
OCEAN	Océano Atlántico Ltda.	Argentina
OLDWO	Old World Delicatessen	USA
OTTIK	Ottilies Käseladen	Germany
PARIS	Paris spécialités	France
PERIC	Pericles Comidas clásicas	Mexico
PICCO	Piccolo und mehr	Austria
PRINI	Princesa Isabel Vinhos	Portugal
QUEDE	Que Delícia	Brazil
QUEEN	Queen Cozinha	Brazil
QUICK	QUICK-Stop	Germany
RANCH	Rancho grande	Argentina
RATTC	Rattlesnake Canyon Grocery	USA
REGGC	Reggiani Caseifici	Italy
RICAR	Ricardo Adocicados	Brazil
RICSU	Richter Supermarkt	Switzerland
ROMEY	Romero y tomillo	Spain
SANTG	Santé Gourmet	Norway
SAVEA	Save-a-lot Markets	USA
SEVES	Seven Seas Imports	UK
SIMOB	Simons bistro	Denmark
SPECD	Spécialités du monde	France
SPLIR	Split Rail Beer & Ale	USA
SUPRD	Suprêmes délices	Belgium
THEBI	The Big Cheese	USA
THECR	The Cracker Box	USA
TOMSP	Toms Spezialitäten	Germany
TORTU	Tortuga Restaurante	Mexico
TRADH	Tradição Hipermercados	Brazil
TRAIH	Trail's Head Gourmet Provisioners	USA
VAFFE	Vaffeljernet	Denmark
VALON	IT	\N
VICTE	Victuailles en stock	France
VINET	Vins et alcools Chevalier	France
Val2 	IT	\N
WANDK	Die Wandernde Kuh	Germany
WARTH	Wartian Herkku	Finland
WELLI	Wellington Importadora	Brazil
WHITC	White Clover Markets	USA
WILMK	Wilman Kala	Finland
WOLZA	Wolski  Zajazd	Poland
\.


--
-- Data for Name: Dim_ProductCategories; Type: TABLE DATA; Schema: wh_nw_aggregates; Owner: -
--

COPY wh_nw_aggregates."Dim_ProductCategories" ("Category_ID", "Category_Name") FROM stdin;
1	Beverages
2	Condiments
3	Confections
4	Dairy Products
5	Grains/Cereals
6	Meat/Poultry
7	Produce
8	Seafood
\.


--
-- Data for Name: Dim_Products; Type: TABLE DATA; Schema: wh_nw_aggregates; Owner: -
--

COPY wh_nw_aggregates."Dim_Products" ("Product_ID", "Product_Name", "Category_ID", "List_Unit_Price") FROM stdin;
1	Chai	1	18.0000000000
2	Chang	1	19.0000000000
3	Aniseed Syrup	2	10.0000000000
4	Chef Anton's Cajun Seasoning	2	22.0000000000
5	Chef Anton's Gumbo Mix	2	21.3500000000
6	Grandma's Boysenberry Spread	2	25.0000000000
7	Uncle Bob's Organic Dried Pears	7	30.0000000000
8	Northwoods Cranberry Sauce	2	40.0000000000
9	Mishi Kobe Niku	6	97.0000000000
10	Ikura	8	31.0000000000
11	Queso Cabrales	4	21.0000000000
12	Queso Manchego La Pastora	4	38.0000000000
13	Konbu	8	6.0000000000
14	Tofu	7	23.2500000000
15	Genen Shouyu	2	15.5000000000
16	Pavlova	3	17.4500000000
17	Alice Mutton	6	39.0000000000
18	Carnarvon Tigers	8	62.5000000000
19	Teatime Chocolate Biscuits	3	9.2000000000
20	Sir Rodney's Marmalade	3	81.0000000000
21	Sir Rodney's Scones	3	10.0000000000
22	Gustaf's Knäckebröd	5	21.0000000000
23	Tunnbröd	5	9.0000000000
24	Guaraná Fantástica	1	4.5000000000
25	NuNuCa Nuß-Nougat-Creme	3	14.0000000000
26	Gumbär Gummibärchen	3	31.2300000000
27	Schoggi Schokolade	3	43.9000000000
28	Rössle Sauerkraut	7	45.6000000000
29	Thüringer Rostbratwurst	6	123.7900000000
30	Nord-Ost Matjeshering	8	25.8900000000
31	Gorgonzola Telino	4	12.5000000000
32	Mascarpone Fabioli	4	32.0000000000
33	Geitost	4	2.5000000000
34	Sasquatch Ale	1	14.0000000000
35	Steeleye Stout	1	18.0000000000
36	Inlagd Sill	8	19.0000000000
37	Gravad lax	8	26.0000000000
38	Côte de Blaye	1	263.5000000000
39	Chartreuse verte	1	18.0000000000
40	Boston Crab Meat	8	18.4000000000
41	Jack's New England Clam Chowder	8	9.6500000000
42	Singaporean Hokkien Fried Mee	5	14.0000000000
43	Ipoh Coffee	1	46.0000000000
44	Gula Malacca	2	19.4500000000
45	Rogede sild	8	9.5000000000
46	Spegesild	8	12.0000000000
47	Zaanse koeken	3	9.5000000000
48	Chocolade	3	12.7500000000
49	Maxilaku	3	20.0000000000
50	Valkoinen suklaa	3	16.2500000000
51	Manjimup Dried Apples	7	53.0000000000
52	Filo Mix	5	7.0000000000
53	Perth Pasties	6	32.8000000000
54	Tourtière	6	7.4500000000
55	Pâté chinois	6	24.0000000000
56	Gnocchi di nonna Alice	5	38.0000000000
57	Ravioli Angelo	5	19.5000000000
58	Escargots de Bourgogne	8	13.2500000000
59	Raclette Courdavault	4	55.0000000000
60	Camembert Pierrot	4	34.0000000000
61	Sirop d'érable	2	28.5000000000
62	Tarte au sucre	3	49.3000000000
63	Vegie-spread	2	43.9000000000
64	Wimmers gute Semmelknödel	5	33.2500000000
65	Louisiana Fiery Hot Pepper Sauce	2	21.0500000000
66	Louisiana Hot Spiced Okra	2	17.0000000000
67	Laughing Lumberjack Lager	1	14.0000000000
68	Scottish Longbreads	3	12.5000000000
69	Gudbrandsdalsost	4	36.0000000000
70	Outback Lager	1	15.0000000000
71	Flotemysost	4	21.5000000000
72	Mozzarella di Giovanni	4	34.8000000000
73	Röd Kaviar	8	15.0000000000
74	Longlife Tofu	7	10.0000000000
75	Rhönbräu Klosterbier	1	7.7500000000
76	Lakkalikööri	1	18.0000000000
77	Original Frankfurter grüne Soße	2	13.0000000000
\.


--
-- Data for Name: Fact_OrderLines; Type: TABLE DATA; Schema: wh_nw_aggregates; Owner: -
--

COPY wh_nw_aggregates."Fact_OrderLines" ("Order_ID", "Product_ID", "Unit_Price", "Quantity", "Discount_Rate") FROM stdin;
10248	11	14.0000000000	12	0.0000000000
10248	42	9.8000000000	10	0.0000000000
10248	72	34.8000000000	5	0.0000000000
10249	14	18.6000000000	9	0.0000000000
10249	51	42.4000000000	40	0.0000000000
10250	41	7.7000000000	10	0.0000000000
10250	51	42.4000000000	35	0.1500000000
10250	65	16.8000000000	15	0.1500000000
10251	22	16.8000000000	6	0.0500000000
10251	57	15.6000000000	15	0.0500000000
10251	65	16.8000000000	20	0.0000000000
10252	20	64.8000000000	40	0.0500000000
10252	33	2.0000000000	25	0.0500000000
10252	60	27.2000000000	40	0.0000000000
10253	31	10.0000000000	20	0.0000000000
10253	39	14.4000000000	42	0.0000000000
10253	49	16.0000000000	40	0.0000000000
10254	24	3.6000000000	15	0.1500000000
10254	55	19.2000000000	21	0.1500000000
10254	74	8.0000000000	21	0.0000000000
10255	2	15.2000000000	20	0.0000000000
10255	16	13.9000000000	35	0.0000000000
10255	36	15.2000000000	25	0.0000000000
10255	59	44.0000000000	30	0.0000000000
10256	53	26.2000000000	15	0.0000000000
10256	77	10.4000000000	12	0.0000000000
10257	27	35.1000000000	25	0.0000000000
10257	39	14.4000000000	6	0.0000000000
10257	77	10.4000000000	15	0.0000000000
10258	2	15.2000000000	50	0.2000000000
10258	5	17.0000000000	65	0.2000000000
10258	32	25.6000000000	6	0.2000000000
10259	21	8.0000000000	10	0.0000000000
10259	37	20.8000000000	1	0.0000000000
10260	41	7.7000000000	16	0.2500000000
10260	57	15.6000000000	50	0.0000000000
10260	62	39.4000000000	15	0.2500000000
10260	70	12.0000000000	21	0.2500000000
10261	21	8.0000000000	20	0.0000000000
10261	35	14.4000000000	20	0.0000000000
10262	5	17.0000000000	12	0.2000000000
10262	7	24.0000000000	15	0.0000000000
10262	56	30.4000000000	2	0.0000000000
10263	16	13.9000000000	60	0.2500000000
10263	24	3.6000000000	28	0.0000000000
10263	30	20.7000000000	60	0.2500000000
10263	74	8.0000000000	36	0.2500000000
10264	2	15.2000000000	35	0.0000000000
10264	41	7.7000000000	25	0.1500000000
10265	17	31.2000000000	30	0.0000000000
10265	70	12.0000000000	20	0.0000000000
10266	12	30.4000000000	12	0.0500000000
10267	40	14.7000000000	50	0.0000000000
10267	59	44.0000000000	70	0.1500000000
10267	76	14.4000000000	15	0.1500000000
10268	29	99.0000000000	10	0.0000000000
10268	72	27.8000000000	4	0.0000000000
10269	33	2.0000000000	60	0.0500000000
10269	72	27.8000000000	20	0.0500000000
10270	36	15.2000000000	30	0.0000000000
10270	43	36.8000000000	25	0.0000000000
10271	33	2.0000000000	24	0.0000000000
10272	20	64.8000000000	6	0.0000000000
10272	31	10.0000000000	40	0.0000000000
10272	72	27.8000000000	24	0.0000000000
10273	10	24.8000000000	24	0.0500000000
10273	31	10.0000000000	15	0.0500000000
10273	33	2.0000000000	20	0.0000000000
10273	40	14.7000000000	60	0.0500000000
10273	76	14.4000000000	33	0.0500000000
10274	71	17.2000000000	20	0.0000000000
10274	72	27.8000000000	7	0.0000000000
10275	24	3.6000000000	12	0.0500000000
10275	59	44.0000000000	6	0.0500000000
10276	10	24.8000000000	15	0.0000000000
10276	13	4.8000000000	10	0.0000000000
10277	28	36.4000000000	20	0.0000000000
10277	62	39.4000000000	12	0.0000000000
10278	44	15.5000000000	16	0.0000000000
10278	59	44.0000000000	15	0.0000000000
10278	63	35.1000000000	8	0.0000000000
10278	73	12.0000000000	25	0.0000000000
10279	17	31.2000000000	15	0.2500000000
10280	24	3.6000000000	12	0.0000000000
10280	55	19.2000000000	20	0.0000000000
10280	75	6.2000000000	30	0.0000000000
10281	19	7.3000000000	1	0.0000000000
10281	24	3.6000000000	6	0.0000000000
10281	35	14.4000000000	4	0.0000000000
10282	30	20.7000000000	6	0.0000000000
10282	57	15.6000000000	2	0.0000000000
10283	15	12.4000000000	20	0.0000000000
10283	19	7.3000000000	18	0.0000000000
10283	60	27.2000000000	35	0.0000000000
10283	72	27.8000000000	3	0.0000000000
10284	27	35.1000000000	15	0.2500000000
10284	44	15.5000000000	21	0.0000000000
10284	60	27.2000000000	20	0.2500000000
10284	67	11.2000000000	5	0.2500000000
10285	1	14.4000000000	45	0.2000000000
10285	40	14.7000000000	40	0.2000000000
10285	53	26.2000000000	36	0.2000000000
10286	35	14.4000000000	100	0.0000000000
10286	62	39.4000000000	40	0.0000000000
10287	16	13.9000000000	40	0.1500000000
10287	34	11.2000000000	20	0.0000000000
10287	46	9.6000000000	15	0.1500000000
10288	54	5.9000000000	10	0.1000000000
10288	68	10.0000000000	3	0.1000000000
10289	3	8.0000000000	30	0.0000000000
10289	64	26.6000000000	9	0.0000000000
10290	5	17.0000000000	20	0.0000000000
10290	29	99.0000000000	15	0.0000000000
10290	49	16.0000000000	15	0.0000000000
10290	77	10.4000000000	10	0.0000000000
10291	13	4.8000000000	20	0.1000000000
10291	44	15.5000000000	24	0.1000000000
10291	51	42.4000000000	2	0.1000000000
10292	20	64.8000000000	20	0.0000000000
10293	18	50.0000000000	12	0.0000000000
10293	24	3.6000000000	10	0.0000000000
10293	63	35.1000000000	5	0.0000000000
10293	75	6.2000000000	6	0.0000000000
10294	1	14.4000000000	18	0.0000000000
10294	17	31.2000000000	15	0.0000000000
10294	43	36.8000000000	15	0.0000000000
10294	60	27.2000000000	21	0.0000000000
10294	75	6.2000000000	6	0.0000000000
10295	56	30.4000000000	4	0.0000000000
10296	11	16.8000000000	12	0.0000000000
10296	16	13.9000000000	30	0.0000000000
10296	69	28.8000000000	15	0.0000000000
10297	39	14.4000000000	60	0.0000000000
10297	72	27.8000000000	20	0.0000000000
10298	2	15.2000000000	40	0.0000000000
10298	36	15.2000000000	40	0.2500000000
10298	59	44.0000000000	30	0.2500000000
10298	62	39.4000000000	15	0.0000000000
10299	19	7.3000000000	15	0.0000000000
10299	70	12.0000000000	20	0.0000000000
10300	66	13.6000000000	30	0.0000000000
10300	68	10.0000000000	20	0.0000000000
10301	40	14.7000000000	10	0.0000000000
10301	56	30.4000000000	20	0.0000000000
10302	17	31.2000000000	40	0.0000000000
10302	28	36.4000000000	28	0.0000000000
10302	43	36.8000000000	12	0.0000000000
10303	40	14.7000000000	40	0.1000000000
10303	65	16.8000000000	30	0.1000000000
10303	68	10.0000000000	15	0.1000000000
10304	49	16.0000000000	30	0.0000000000
10304	59	44.0000000000	10	0.0000000000
10304	71	17.2000000000	2	0.0000000000
10305	18	50.0000000000	25	0.1000000000
10305	29	99.0000000000	25	0.1000000000
10305	39	14.4000000000	30	0.1000000000
10306	30	20.7000000000	10	0.0000000000
10306	53	26.2000000000	10	0.0000000000
10306	54	5.9000000000	5	0.0000000000
10307	62	39.4000000000	10	0.0000000000
10307	68	10.0000000000	3	0.0000000000
10308	69	28.8000000000	1	0.0000000000
10308	70	12.0000000000	5	0.0000000000
10309	4	17.6000000000	20	0.0000000000
10309	6	20.0000000000	30	0.0000000000
10309	42	11.2000000000	2	0.0000000000
10309	43	36.8000000000	20	0.0000000000
10309	71	17.2000000000	3	0.0000000000
10310	16	13.9000000000	10	0.0000000000
10310	62	39.4000000000	5	0.0000000000
10311	42	11.2000000000	6	0.0000000000
10311	69	28.8000000000	7	0.0000000000
10312	28	36.4000000000	4	0.0000000000
10312	43	36.8000000000	24	0.0000000000
10312	53	26.2000000000	20	0.0000000000
10312	75	6.2000000000	10	0.0000000000
10313	36	15.2000000000	12	0.0000000000
10314	32	25.6000000000	40	0.1000000000
10314	58	10.6000000000	30	0.1000000000
10314	62	39.4000000000	25	0.1000000000
10315	34	11.2000000000	14	0.0000000000
10315	70	12.0000000000	30	0.0000000000
10316	41	7.7000000000	10	0.0000000000
10316	62	39.4000000000	70	0.0000000000
10317	1	14.4000000000	20	0.0000000000
10318	41	7.7000000000	20	0.0000000000
10318	76	14.4000000000	6	0.0000000000
10319	17	31.2000000000	8	0.0000000000
10319	28	36.4000000000	14	0.0000000000
10319	76	14.4000000000	30	0.0000000000
10320	71	17.2000000000	30	0.0000000000
10321	35	14.4000000000	10	0.0000000000
10322	52	5.6000000000	20	0.0000000000
10323	15	12.4000000000	5	0.0000000000
10323	25	11.2000000000	4	0.0000000000
10323	39	14.4000000000	4	0.0000000000
10324	16	13.9000000000	21	0.1500000000
10324	35	14.4000000000	70	0.1500000000
10324	46	9.6000000000	30	0.0000000000
10324	59	44.0000000000	40	0.1500000000
10324	63	35.1000000000	80	0.1500000000
10325	6	20.0000000000	6	0.0000000000
10325	13	4.8000000000	12	0.0000000000
10325	14	18.6000000000	9	0.0000000000
10325	31	10.0000000000	4	0.0000000000
10325	72	27.8000000000	40	0.0000000000
10326	4	17.6000000000	24	0.0000000000
10326	57	15.6000000000	16	0.0000000000
10326	75	6.2000000000	50	0.0000000000
10327	2	15.2000000000	25	0.2000000000
10327	11	16.8000000000	50	0.2000000000
10327	30	20.7000000000	35	0.2000000000
10327	58	10.6000000000	30	0.2000000000
10328	59	44.0000000000	9	0.0000000000
10328	65	16.8000000000	40	0.0000000000
10328	68	10.0000000000	10	0.0000000000
10329	19	7.3000000000	10	0.0500000000
10329	30	20.7000000000	8	0.0500000000
10329	38	210.8000000000	20	0.0500000000
10329	56	30.4000000000	12	0.0500000000
10330	26	24.9000000000	50	0.1500000000
10330	72	27.8000000000	25	0.1500000000
10331	54	5.9000000000	15	0.0000000000
10332	18	50.0000000000	40	0.2000000000
10332	42	11.2000000000	10	0.2000000000
10332	47	7.6000000000	16	0.2000000000
10333	14	18.6000000000	10	0.0000000000
10333	21	8.0000000000	10	0.1000000000
10333	71	17.2000000000	40	0.1000000000
10334	52	5.6000000000	8	0.0000000000
10334	68	10.0000000000	10	0.0000000000
10335	2	15.2000000000	7	0.2000000000
10335	31	10.0000000000	25	0.2000000000
10335	32	25.6000000000	6	0.2000000000
10335	51	42.4000000000	48	0.2000000000
10336	4	17.6000000000	18	0.1000000000
10337	23	7.2000000000	40	0.0000000000
10337	26	24.9000000000	24	0.0000000000
10337	36	15.2000000000	20	0.0000000000
10337	37	20.8000000000	28	0.0000000000
10337	72	27.8000000000	25	0.0000000000
10338	17	31.2000000000	20	0.0000000000
10338	30	20.7000000000	15	0.0000000000
10339	4	17.6000000000	10	0.0000000000
10339	17	31.2000000000	70	0.0500000000
10339	62	39.4000000000	28	0.0000000000
10340	18	50.0000000000	20	0.0500000000
10340	41	7.7000000000	12	0.0500000000
10340	43	36.8000000000	40	0.0500000000
10341	33	2.0000000000	8	0.0000000000
10341	59	44.0000000000	9	0.1500000000
10342	2	15.2000000000	24	0.2000000000
10342	31	10.0000000000	56	0.2000000000
10342	36	15.2000000000	40	0.2000000000
10342	55	19.2000000000	40	0.2000000000
10343	64	26.6000000000	50	0.0000000000
10343	68	10.0000000000	4	0.0500000000
10343	76	14.4000000000	15	0.0000000000
10344	4	17.6000000000	35	0.0000000000
10344	8	32.0000000000	70	0.2500000000
10345	8	32.0000000000	70	0.0000000000
10345	19	7.3000000000	80	0.0000000000
10345	42	11.2000000000	9	0.0000000000
10346	17	31.2000000000	36	0.1000000000
10346	56	30.4000000000	20	0.0000000000
10347	25	11.2000000000	10	0.0000000000
10347	39	14.4000000000	50	0.1500000000
10347	40	14.7000000000	4	0.0000000000
10347	75	6.2000000000	6	0.1500000000
\.


--
-- Data for Name: Fact_Orders; Type: TABLE DATA; Schema: wh_nw_aggregates; Owner: -
--

COPY wh_nw_aggregates."Fact_Orders" ("Order_ID", "Customer_ID", "Order_Date", "Freight_Charge") FROM stdin;
10248	VINET	2016-07-04 00:00:00	16.7500000000
10249	TOMSP	2016-07-05 00:00:00	22.2500000000
10250	HANAR	2016-07-08 00:00:00	25.0000000000
10251	VICTE	2016-07-08 00:00:00	20.2500000000
10252	SUPRD	2016-07-09 00:00:00	36.2500000000
10253	HANAR	2016-07-10 00:00:00	35.5000000000
10254	CHOPS	2016-07-11 00:00:00	24.2500000000
10255	RICSU	2016-07-12 00:00:00	37.5000000000
10256	WELLI	2016-07-15 00:00:00	16.7500000000
10257	HILAA	2016-07-16 00:00:00	21.5000000000
10258	ERNSH	2016-07-17 00:00:00	40.2500000000
10259	CENTC	2016-07-18 00:00:00	12.7500000000
10260	OTTIK	2016-07-19 00:00:00	35.5000000000
10261	QUEDE	2016-07-19 00:00:00	20.0000000000
10262	RATTC	2016-07-22 00:00:00	17.2500000000
10263	ERNSH	2016-07-23 00:00:00	56.0000000000
10264	FOLKO	2016-07-24 00:00:00	25.0000000000
10265	BLONP	2016-07-25 00:00:00	22.5000000000
10266	WARTH	2016-07-26 00:00:00	13.0000000000
10267	FRANK	2016-07-29 00:00:00	43.7500000000
10268	GROSR	2016-07-30 00:00:00	13.5000000000
10269	WHITC	2016-07-31 00:00:00	30.0000000000
10270	WARTH	2016-08-01 00:00:00	23.7500000000
10271	SPLIR	2016-08-01 00:00:00	16.0000000000
10272	RATTC	2016-08-02 00:00:00	27.5000000000
10273	QUICK	2016-08-05 00:00:00	48.0000000000
10274	VINET	2016-08-06 00:00:00	16.7500000000
10275	MAGAA	2016-08-07 00:00:00	14.5000000000
10276	TORTU	2016-08-08 00:00:00	16.2500000000
10277	MORGK	2016-08-09 00:00:00	18.0000000000
10278	BERGS	2016-08-12 00:00:00	26.0000000000
10279	LEHMS	2016-08-13 00:00:00	13.7500000000
10280	BERGS	2016-08-14 00:00:00	25.5000000000
10281	ROMEY	2016-08-14 00:00:00	12.7500000000
10282	ROMEY	2016-08-15 00:00:00	12.0000000000
10283	LILAS	2016-08-16 00:00:00	29.0000000000
10284	LEHMS	2016-08-19 00:00:00	25.2500000000
10285	QUICK	2016-08-20 00:00:00	40.2500000000
10286	QUICK	2016-08-21 00:00:00	45.0000000000
10287	RICAR	2016-08-22 00:00:00	28.7500000000
10288	REGGC	2016-08-23 00:00:00	13.2500000000
10289	BSBEV	2016-08-26 00:00:00	19.7500000000
10290	COMMI	2016-08-27 00:00:00	25.0000000000
10291	QUEDE	2016-08-27 00:00:00	21.5000000000
10292	TRADH	2016-08-28 00:00:00	15.0000000000
10293	TORTU	2016-08-29 00:00:00	18.2500000000
10294	RATTC	2016-08-30 00:00:00	28.7500000000
10295	VINET	2016-09-02 00:00:00	11.0000000000
10296	LILAS	2016-09-03 00:00:00	24.2500000000
10297	BLONP	2016-09-04 00:00:00	30.0000000000
10298	HUNGO	2016-09-05 00:00:00	41.2500000000
10299	RICAR	2016-09-06 00:00:00	18.7500000000
10300	MAGAA	2016-09-09 00:00:00	22.5000000000
10301	WANDK	2016-09-09 00:00:00	17.5000000000
10302	SUPRD	2016-09-10 00:00:00	30.0000000000
10303	GODOS	2016-09-11 00:00:00	31.2500000000
10304	TORTU	2016-09-12 00:00:00	20.5000000000
10305	OLDWO	2016-09-13 00:00:00	30.0000000000
10306	ROMEY	2016-09-16 00:00:00	16.2500000000
10307	LONEP	2016-09-17 00:00:00	13.2500000000
10308	ANATR	2016-09-18 00:00:00	11.5000000000
10309	HUNGO	2016-09-19 00:00:00	28.7500000000
10310	THEBI	2016-09-20 00:00:00	13.7500000000
10311	DUMON	2016-09-20 00:00:00	13.2500000000
10312	WANDK	2016-09-23 00:00:00	24.5000000000
10313	QUICK	2016-09-24 00:00:00	13.0000000000
10314	RATTC	2016-09-25 00:00:00	33.7500000000
10315	ISLAT	2016-09-26 00:00:00	21.0000000000
10316	RATTC	2016-09-27 00:00:00	30.0000000000
10317	LONEP	2016-09-30 00:00:00	15.0000000000
10318	ISLAT	2016-10-01 00:00:00	16.5000000000
10319	TORTU	2016-10-02 00:00:00	23.0000000000
10320	WARTH	2016-10-03 00:00:00	17.5000000000
10321	ISLAT	2016-10-03 00:00:00	12.5000000000
10322	PERIC	2016-10-04 00:00:00	15.0000000000
10323	KOENE	2016-10-07 00:00:00	13.2500000000
10324	SAVEA	2016-10-08 00:00:00	70.2500000000
10325	KOENE	2016-10-09 00:00:00	27.7500000000
10326	BOLID	2016-10-10 00:00:00	32.5000000000
10327	FOLKO	2016-10-11 00:00:00	45.0000000000
10328	FURIB	2016-10-14 00:00:00	24.7500000000
10329	SPLIR	2016-10-15 00:00:00	22.5000000000
10330	LILAS	2016-10-16 00:00:00	28.7500000000
10331	BONAP	2016-10-16 00:00:00	13.7500000000
10332	MEREP	2016-10-17 00:00:00	26.5000000000
10333	WARTH	2016-10-18 00:00:00	25.0000000000
10334	VICTE	2016-10-21 00:00:00	14.5000000000
10335	HUNGO	2016-10-22 00:00:00	31.5000000000
10336	PRINI	2016-10-23 00:00:00	14.5000000000
10337	FRANK	2016-10-24 00:00:00	44.2500000000
10338	OLDWO	2016-10-25 00:00:00	18.7500000000
10339	MEREP	2016-10-28 00:00:00	37.0000000000
10340	BONAP	2016-10-29 00:00:00	28.0000000000
10341	SIMOB	2016-10-29 00:00:00	14.2500000000
10342	FRANK	2016-10-30 00:00:00	50.0000000000
10343	LEHMS	2016-10-31 00:00:00	27.2500000000
10344	WHITC	2016-11-01 00:00:00	36.2500000000
10345	QUICK	2016-11-04 00:00:00	49.7500000000
10346	RATTC	2016-11-05 00:00:00	24.0000000000
10347	FAMIA	2016-11-06 00:00:00	27.5000000000
\.


--
-- Data for Name: daxora_warehouse_publications_v1; Type: TABLE DATA; Schema: wh_nw_aggregates; Owner: -
--

COPY wh_nw_aggregates.daxora_warehouse_publications_v1 (publication_id, model_id, validated_at, manifest) FROM stdin;
7a6e14d8-be67-4486-a6d9-3d0e861303fb	b53fba01-80fb-460b-95e4-279018e88a49	2026-12-15 19:11:55.062384+04	{"tables": [{"runId": "61b88814-22cd-f397-2c6a-ff49224658ed", "loadMode": "Full", "rowsRead": 93, "semantics": {"role": "Dimension", "grain": "one row per customer_id", "modelId": "b53fba01-80fb-460b-95e4-279018e88a49", "catalogNote": null, "description": "Customer master with company name and country.", "factPattern": null, "businessName": "Customers", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "customer_id", "aggregation": "CountDistinct", "description": "Customer Id is a String(max) identifier from public.nw_customers.customer_id.", "businessName": "Customer ID", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 1}, {"role": "Attribute", "sourceName": "company_name", "aggregation": "None", "description": "Company Name is a String(max) attribute from public.nw_customers.company_name.", "businessName": "Company Name", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Attribute", "sourceName": "country", "aggregation": "None", "description": "Country is a String(max) code from public.nw_customers.country.", "businessName": "Country", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [{"kind": "Outer whitespace", "count": 1, "countUnit": "rows", "profiledRows": 93, "sourceColumns": ["customer_id"], "completeProfile": true, "recommendedAction": "Preserve identifiers; approved text preparation may trim descriptive attributes."}, {"kind": "Missing value", "count": 2, "countUnit": "rows", "profiledRows": 93, "sourceColumns": ["country"], "completeProfile": true, "recommendedAction": "Review whether missing values are valid for this business attribute."}], "declaredSourceKey": ["customer_id"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Count distinct customer_id is valid; no measures to aggregate.", "preparation": "Preserve customer_id as-is; do not trim identifiers. For descriptive attributes, consider trimming whitespace if needed, but review missing country values before imputing.", "refreshReason": "No unambiguous change marker was measured; full read is required unless native change capture is confirmed."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "bc6cb7cb-8888-4e02-a117-3cfc8433ff68", "reconciled": true, "completedAt": "2026-12-15T15:09:38.5134803+00:00", "rowsWritten": 93, "qualityScore": null, "rowsRejected": 0, "sourceObject": "public.nw_customers", "outputColumns": [{"name": "Customer_ID", "sources": ["source.customer_id"], "nullable": false, "operations": ["rename customer_id -> Customer_ID", "convert text -> String(max)"], "canonicalType": "String(max)"}, {"name": "Company_Name", "sources": ["source.company_name"], "nullable": true, "operations": ["rename company_name -> Company_Name", "convert text -> String(max)"], "canonicalType": "String(max)"}, {"name": "Country", "sources": ["source.country"], "nullable": true, "operations": ["rename country -> Country", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "6d20a4bd0f891b23864bce1604f1f74604e2f8f82ef883a059f2184e04bb3c4a", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Customers", "destinationSchema": "wh_nw_aggregates", "destinationCatalog": {"columns": [{"name": "Customer_ID", "type": "text", "scale": 0, "nullable": false, "maxLength": -1, "precision": 0, "description": null}, {"name": "Company_Name", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Country", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_Customers_pkey", "filter": null, "unique": true, "columns": [{"name": "Customer_ID", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "bf308997-cb5c-ddb5-4aff-612e0d199e6b", "loadMode": "Full", "rowsRead": 8, "semantics": {"role": "Dimension", "grain": "one row per category_id", "modelId": "b53fba01-80fb-460b-95e4-279018e88a49", "catalogNote": null, "description": "Product category lookup.", "factPattern": null, "businessName": "Product Categories", "orphanPolicy": 0, "relationships": [], "sourceColumns": [{"role": "Identifier", "sourceName": "category_id", "aggregation": "CountDistinct", "description": "Category Id is a Int32 identifier from public.nw_categories.category_id.", "businessName": "Category ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Identifier", "sourceName": "category_name", "aggregation": "CountDistinct", "description": "Category Name is a String(max) identifier from public.nw_categories.category_name.", "businessName": "Category Name", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["category_id"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Count distinct category_id is valid; no measures to aggregate.", "preparation": "No preparation needed; category_id unique and non-null.", "refreshReason": "No unambiguous change marker was measured; full read is required unless native change capture is confirmed."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "9fe3d5bf-be1e-40d6-8e09-f7345ea72bf4", "reconciled": true, "completedAt": "2026-12-15T15:09:52.7912398+00:00", "rowsWritten": 8, "qualityScore": null, "rowsRejected": 0, "sourceObject": "public.nw_categories", "outputColumns": [{"name": "Category_ID", "sources": ["source.category_id"], "nullable": false, "operations": ["rename category_id -> Category_ID", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Category_Name", "sources": ["source.category_name"], "nullable": true, "operations": ["rename category_name -> Category_Name", "convert text -> String(max)"], "canonicalType": "String(max)"}], "packageSha256": "dd62fef1f2b015c31e9dcc5167d580f58f8ca3a76dc5d7bdc2b47746c9cf4c5d", "qualityChecks": [], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_ProductCategories", "destinationSchema": "wh_nw_aggregates", "destinationCatalog": {"columns": [{"name": "Category_ID", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Category_Name", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}], "indexes": [{"name": "Dim_ProductCategories_pkey", "filter": null, "unique": true, "columns": [{"name": "Category_ID", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "a58fe40a-2701-bdab-aff6-ca24b39c4e05", "loadMode": "Full", "rowsRead": 77, "semantics": {"role": "Dimension", "grain": "one row per product_id", "modelId": "b53fba01-80fb-460b-95e4-279018e88a49", "catalogNote": null, "description": "Product master with category and list price.", "factPattern": null, "businessName": "Products", "orphanPolicy": 0, "relationships": [{"members": [{"source": "category_id", "target": "category_id"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 77, "targetSource": "public.nw_categories", "matchedDistinct": 8, "publishedTarget": "wh_nw_aggregates.Dim_ProductCategories", "comparedDistinct": 8, "completeEvidence": true, "destinationMembers": [{"source": "Category_ID", "target": "Category_ID"}], "publishedTargetKey": "Category_ID", "publishedForeignKey": "Category_ID", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "product_id", "aggregation": "CountDistinct", "description": "Product Id is a Int32 identifier from public.nw_products.product_id.", "businessName": "Product ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Identifier", "sourceName": "product_name", "aggregation": "CountDistinct", "description": "Product Name is a String(max) identifier from public.nw_products.product_name.", "businessName": "Product Name", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "category_id", "aggregation": "None", "description": "Category Id is a candidate reference on Nw Products. Use the approved relationship for its target and cardinality.", "businessName": "Category ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "unit_price", "aggregation": "None", "description": "Unit Price is a numeric measure at the grain of Nw Products.", "businessName": "List Unit Price", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["product_id"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Count distinct product_id is valid; unit_price is a list price and should not be summed across products. Use for reference only.", "preparation": "No preparation needed; product_id unique and non-null.", "refreshReason": "No unambiguous change marker was measured; full read is required unless native change capture is confirmed."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "cfb62dd8-b2ea-422b-b129-95b4625208be", "reconciled": true, "completedAt": "2026-12-15T15:10:13.273365+00:00", "rowsWritten": 77, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "public.nw_products", "outputColumns": [{"name": "Product_ID", "sources": ["source.product_id"], "nullable": false, "operations": ["rename product_id -> Product_ID", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Product_Name", "sources": ["source.product_name"], "nullable": true, "operations": ["rename product_name -> Product_Name", "convert text -> String(max)"], "canonicalType": "String(max)"}, {"name": "Category_ID", "sources": ["source.category_id"], "nullable": true, "operations": ["rename category_id -> Category_ID", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "List_Unit_Price", "sources": ["source.unit_price"], "nullable": true, "operations": ["rename unit_price -> List_Unit_Price", "convert numeric -> Decimal(38,10)", "trim"], "canonicalType": "Decimal(38,10)"}], "packageSha256": "08ce77cecb155657e6555afd9f46535a88e87daaac7e6f957eca09102f1128b4", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Product Categories", "failed": 0, "passed": true, "checked": 77, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Dim_Products", "destinationSchema": "wh_nw_aggregates", "destinationCatalog": {"columns": [{"name": "Product_ID", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Product_Name", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Category_ID", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "List_Unit_Price", "type": "numeric(38,10)", "scale": 10, "nullable": true, "maxLength": -1, "precision": 38, "description": null}], "indexes": [{"name": "Dim_Products_pkey", "filter": null, "unique": true, "columns": [{"name": "Product_ID", "ordinal": 1, "included": false}], "primary": true, "disabled": false, "uniqueConstraint": false}], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "017c4371-2bd1-f335-8970-143bea145eaa", "loadMode": "Full", "rowsRead": 100, "semantics": {"role": "Fact", "grain": "one row per order_id", "modelId": "b53fba01-80fb-460b-95e4-279018e88a49", "catalogNote": null, "description": "Order header with customer, order date, and freight charges.", "factPattern": null, "businessName": "Orders", "orphanPolicy": 0, "relationships": [{"members": [{"source": "customer_id", "target": "customer_id"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 100, "targetSource": "public.nw_customers", "matchedDistinct": 53, "publishedTarget": "wh_nw_aggregates.Dim_Customers", "comparedDistinct": 53, "completeEvidence": true, "destinationMembers": [{"source": "Customer_ID", "target": "Customer_ID"}], "publishedTargetKey": "Customer_ID", "publishedForeignKey": "Customer_ID", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "order_id", "aggregation": "CountDistinct", "description": "Order Id is a Int32 identifier from public.nw_orders.order_id.", "businessName": "Order ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "customer_id", "aggregation": "None", "description": "Customer Id is a candidate reference on Nw Orders. Use the approved relationship for its target and cardinality.", "businessName": "Customer ID", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "order_date", "aggregation": "None", "description": "Order Date is a DateTime temporal attribute of Nw Orders.", "businessName": "Order Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "freight", "aggregation": "None", "description": "Freight is a numeric measure at the grain of Nw Orders.", "businessName": "Freight Charge", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["order_id"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum freight at order grain is valid; do not sum freight across orders without grouping by order or date. For order-level totals, sum freight per order. For line-level totals, join to lines but avoid double-counting freight.", "preparation": "No preparation needed; order_id is unique and non-null.", "refreshReason": "No unambiguous change marker was measured; full read is required unless native change capture is confirmed."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "df5ff67a-20c7-4cd1-8e83-783d30f84e6e", "reconciled": true, "completedAt": "2026-12-15T15:10:33.7387236+00:00", "rowsWritten": 100, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "public.nw_orders", "outputColumns": [{"name": "Order_ID", "sources": ["source.order_id"], "nullable": false, "operations": ["rename order_id -> Order_ID", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Customer_ID", "sources": ["source.customer_id"], "nullable": true, "operations": ["rename customer_id -> Customer_ID", "convert text -> String(max)"], "canonicalType": "String(max)"}, {"name": "Order_Date", "sources": ["source.order_date"], "nullable": true, "operations": ["rename order_date -> Order_Date", "convert timestamp without time zone -> DateTime", "trim"], "canonicalType": "DateTime"}, {"name": "Freight_Charge", "sources": ["source.freight"], "nullable": true, "operations": ["rename freight -> Freight_Charge", "convert numeric -> Decimal(38,10)", "trim"], "canonicalType": "Decimal(38,10)"}], "packageSha256": "62ce608efc7de0097b39280a10a69113ea14ca2ed2ce9cf7d6b69d2e061e1ff8", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Customers", "failed": 0, "passed": true, "checked": 100, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_Orders", "destinationSchema": "wh_nw_aggregates", "destinationCatalog": {"columns": [{"name": "Order_ID", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Customer_ID", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Order_Date", "type": "timestamp without time zone", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Freight_Charge", "type": "numeric(38,10)", "scale": 10, "nullable": true, "maxLength": -1, "precision": 38, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "db7a406a-5f96-57e7-d1de-85ea572440bb", "loadMode": "Full", "rowsRead": 100, "semantics": {"role": "Aggregate", "grain": "one row per Customer_ID + Month", "modelId": "b53fba01-80fb-460b-95e4-279018e88a49", "catalogNote": null, "description": "Order header with customer, order date, and freight charges.", "factPattern": null, "businessName": "Orders", "orphanPolicy": 0, "relationships": [{"members": [{"source": "customer_id", "target": "customer_id"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 100, "targetSource": "public.nw_customers", "matchedDistinct": 53, "publishedTarget": "wh_nw_aggregates.Dim_Customers", "comparedDistinct": 53, "completeEvidence": true, "destinationMembers": [{"source": "Customer_ID", "target": "Customer_ID"}], "publishedTargetKey": "Customer_ID", "publishedForeignKey": "Customer_ID", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "Identifier", "sourceName": "order_id", "aggregation": "CountDistinct", "description": "Order Id is a Int32 identifier from public.nw_orders.order_id.", "businessName": "Order ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "customer_id", "aggregation": "None", "description": "Customer Id is a candidate reference on Nw Orders. Use the approved relationship for its target and cardinality.", "businessName": "Customer ID", "calendarJoin": null, "calendarTable": null, "textPreparation": "Preserve text", "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Date", "sourceName": "order_date", "aggregation": "None", "description": "Order Date is a DateTime temporal attribute of Nw Orders.", "businessName": "Order Date", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "freight", "aggregation": "None", "description": "Freight is a numeric measure at the grain of Nw Orders.", "businessName": "Freight Charge", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["order_id"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum freight at order grain is valid; do not sum freight across orders without grouping by order or date. For order-level totals, sum freight per order. For line-level totals, join to lines but avoid double-counting freight.", "preparation": "No preparation needed; order_id is unique and non-null.", "refreshReason": "No unambiguous change marker was measured; full read is required unless native change capture is confirmed."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "1aa8efba-c8d9-4def-9d2c-17ccac423fda", "reconciled": true, "completedAt": "2026-12-15T15:10:54.1673934+00:00", "rowsWritten": 81, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "public.nw_orders", "outputColumns": [{"name": "Customer_ID", "sources": ["source.customer_id"], "nullable": true, "operations": ["rename customer_id -> Customer_ID", "convert text -> String(max)", "group by"], "canonicalType": "String(max)"}, {"name": "Month", "sources": ["source.order_date"], "nullable": true, "operations": ["derive Month = DATE_TRUNC('month', [Order_Date])", "group by"], "canonicalType": "Date"}, {"name": "Row_Count", "sources": [], "nullable": false, "operations": ["COUNT(*)"], "canonicalType": "Int64"}], "packageSha256": "03c517a8f06d51b4e9c397bce78588846513d561b8a802a0eb79d9beafee88b1", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Customers", "failed": 0, "passed": true, "checked": 81, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Agg_OrdersMonthly", "destinationSchema": "wh_nw_aggregates", "destinationCatalog": {"columns": [{"name": "Customer_ID", "type": "text", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Month", "type": "date", "scale": 0, "nullable": true, "maxLength": -1, "precision": 0, "description": null}, {"name": "Row_Count", "type": "bigint", "scale": 0, "nullable": false, "maxLength": -1, "precision": 64, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "d78b7bd2-820d-c6e1-b20a-e757fce1e3ff", "loadMode": "Full", "rowsRead": 269, "semantics": {"role": "Fact", "grain": "one row per order_id + product_id", "modelId": "b53fba01-80fb-460b-95e4-279018e88a49", "catalogNote": null, "description": "Order line items with product, unit price, quantity, and discount.", "factPattern": null, "businessName": "Order Lines", "orphanPolicy": 0, "relationships": [{"members": [{"source": "order_id", "target": "order_id"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 269, "targetSource": "public.nw_orders", "matchedDistinct": 100, "publishedTarget": "wh_nw_aggregates.Fact_Orders", "comparedDistinct": 100, "completeEvidence": true, "destinationMembers": [{"source": "Order_ID", "target": "Order_ID"}], "publishedTargetKey": "Order_ID", "publishedForeignKey": "Order_ID", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "product_id", "target": "product_id"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 269, "targetSource": "public.nw_products", "matchedDistinct": 72, "publishedTarget": "wh_nw_aggregates.Dim_Products", "comparedDistinct": 72, "completeEvidence": true, "destinationMembers": [{"source": "Product_ID", "target": "Product_ID"}], "publishedTargetKey": "Product_ID", "publishedForeignKey": "Product_ID", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "ForeignKey", "sourceName": "order_id", "aggregation": "None", "description": "Order Id is a candidate reference on Nw Lines. Use the approved relationship for its target and cardinality.", "businessName": "Order ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "product_id", "aggregation": "None", "description": "Product Id is a candidate reference on Nw Lines. Use the approved relationship for its target and cardinality.", "businessName": "Product ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "unit_price", "aggregation": "None", "description": "Unit Price is a numeric measure at the grain of Nw Lines.", "businessName": "Unit Price", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "quantity", "aggregation": "Sum", "description": "Quantity is a numeric measure at the grain of Nw Lines.", "businessName": "Quantity", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "discount", "aggregation": "None", "description": "Discount is a numeric measure at the grain of Nw Lines.", "businessName": "Discount Rate", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["order_id", "product_id"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum quantity and sum derived sale amount are valid at line grain. Do not sum unit_price or discount. When rolling up to order grain, sum line amounts and quantities separately from freight.", "preparation": "No preparation needed; compound key (order_id, product_id) is unique and non-null.", "refreshReason": "No unambiguous change marker was measured; full read is required unless native change capture is confirmed."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "082eddcd-25c7-480b-b6eb-4364b4810b30", "reconciled": true, "completedAt": "2026-12-15T15:11:12.4810789+00:00", "rowsWritten": 269, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "public.nw_lines", "outputColumns": [{"name": "Order_ID", "sources": ["source.order_id"], "nullable": false, "operations": ["rename order_id -> Order_ID", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Product_ID", "sources": ["source.product_id"], "nullable": false, "operations": ["rename product_id -> Product_ID", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Unit_Price", "sources": ["source.unit_price"], "nullable": true, "operations": ["rename unit_price -> Unit_Price", "convert numeric -> Decimal(38,10)", "trim"], "canonicalType": "Decimal(38,10)"}, {"name": "Quantity", "sources": ["source.quantity"], "nullable": true, "operations": ["rename quantity -> Quantity", "convert integer -> Int32", "trim"], "canonicalType": "Int32"}, {"name": "Discount_Rate", "sources": ["source.discount"], "nullable": true, "operations": ["rename discount -> Discount_Rate", "convert numeric -> Decimal(38,10)", "trim"], "canonicalType": "Decimal(38,10)"}], "packageSha256": "1495fcc972216b92a67fd8a29ef7cc408f76449385887fe73517884d250fb39e", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Orders", "failed": 0, "passed": true, "checked": 269, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Products", "failed": 0, "passed": true, "checked": 269, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Fact_OrderLines", "destinationSchema": "wh_nw_aggregates", "destinationCatalog": {"columns": [{"name": "Order_ID", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Product_ID", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Unit_Price", "type": "numeric(38,10)", "scale": 10, "nullable": true, "maxLength": -1, "precision": 38, "description": null}, {"name": "Quantity", "type": "integer", "scale": 0, "nullable": true, "maxLength": -1, "precision": 32, "description": null}, {"name": "Discount_Rate", "type": "numeric(38,10)", "scale": 10, "nullable": true, "maxLength": -1, "precision": 38, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}, {"runId": "acf33d48-8850-ee01-f83e-7dd0c01f70dd", "loadMode": "Full", "rowsRead": 269, "semantics": {"role": "Aggregate", "grain": "one row per Order_ID + Product_ID", "modelId": "b53fba01-80fb-460b-95e4-279018e88a49", "catalogNote": null, "description": "Order line items with product, unit price, quantity, and discount.", "factPattern": null, "businessName": "Order Lines", "orphanPolicy": 0, "relationships": [{"members": [{"source": "order_id", "target": "order_id"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 269, "targetSource": "public.nw_orders", "matchedDistinct": 100, "publishedTarget": "wh_nw_aggregates.Fact_Orders", "comparedDistinct": 100, "completeEvidence": true, "destinationMembers": [{"source": "Order_ID", "target": "Order_ID"}], "publishedTargetKey": "Order_ID", "publishedForeignKey": "Order_ID", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}, {"members": [{"source": "product_id", "target": "product_id"}], "nullRows": 0, "recursive": false, "orphanRows": 0, "cardinality": "ManyToOne", "comparedRows": 269, "targetSource": "public.nw_products", "matchedDistinct": 72, "publishedTarget": "wh_nw_aggregates.Dim_Products", "comparedDistinct": 72, "completeEvidence": true, "destinationMembers": [{"source": "Product_ID", "target": "Product_ID"}], "publishedTargetKey": "Product_ID", "publishedForeignKey": "Product_ID", "destinationConstraintName": null, "destinationConstraintState": "NoVisibleDeclaration"}], "sourceColumns": [{"role": "ForeignKey", "sourceName": "order_id", "aggregation": "None", "description": "Order Id is a candidate reference on Nw Lines. Use the approved relationship for its target and cardinality.", "businessName": "Order ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "ForeignKey", "sourceName": "product_id", "aggregation": "None", "description": "Product Id is a candidate reference on Nw Lines. Use the approved relationship for its target and cardinality.", "businessName": "Product ID", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "unit_price", "aggregation": "None", "description": "Unit Price is a numeric measure at the grain of Nw Lines.", "businessName": "Unit Price", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "quantity", "aggregation": "Sum", "description": "Quantity is a numeric measure at the grain of Nw Lines.", "businessName": "Quantity", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}, {"role": "Measure", "sourceName": "discount", "aggregation": "None", "description": "Discount is a numeric measure at the grain of Nw Lines.", "businessName": "Discount Rate", "calendarJoin": null, "calendarTable": null, "textPreparation": null, "descriptionSource": "Profile", "measurementContext": null, "observedPaddedRows": 0}], "profileFindings": [], "declaredSourceKey": ["order_id", "product_id"], "descriptionSource": "Approved AI suggestion", "operationalAdvice": {"refresh": "FullRead", "aggregation": "Sum quantity and sum derived sale amount are valid at line grain. Do not sum unit_price or discount. When rolling up to order grain, sum line amounts and quantities separately from freight.", "preparation": "No preparation needed; compound key (order_id, product_id) is unique and non-null.", "refreshReason": "No unambiguous change marker was measured; full read is required unless native change capture is confirmed."}, "factPatternEvidence": null, "sourceConstraintCoverage": 1}, "watermark": null, "pipelineId": "5dc2ea5a-8d40-47a8-921d-bd70765dc240", "reconciled": true, "completedAt": "2026-12-15T15:11:32.8758095+00:00", "rowsWritten": 269, "qualityScore": 100, "rowsRejected": 0, "sourceObject": "public.nw_lines", "outputColumns": [{"name": "Order_ID", "sources": ["source.order_id"], "nullable": false, "operations": ["rename order_id -> Order_ID", "convert integer -> Int32", "trim", "group by"], "canonicalType": "Int32"}, {"name": "Product_ID", "sources": ["source.product_id"], "nullable": false, "operations": ["rename product_id -> Product_ID", "convert integer -> Int32", "trim", "group by"], "canonicalType": "Int32"}, {"name": "Sum_Quantity", "sources": ["source.quantity"], "nullable": true, "operations": ["rename quantity -> Quantity", "convert integer -> Int32", "trim", "SUM(Quantity)"], "canonicalType": "Int64"}, {"name": "Row_Count", "sources": [], "nullable": false, "operations": ["COUNT(*)"], "canonicalType": "Int64"}], "packageSha256": "ea4cb5f66317d3560572b1d1a6e22832b059637f34a3d0113ec6d01ce139a0b9", "qualityChecks": [{"kind": "ReferenceExists", "name": "Reference to Orders", "failed": 0, "passed": true, "checked": 269, "severity": "Warn"}, {"kind": "ReferenceExists", "name": "Reference to Products", "failed": 0, "passed": true, "checked": 269, "severity": "Warn"}], "contractVersion": 1, "pipelineVersion": 1, "watermarkColumn": null, "destinationTable": "Agg_OrderLines", "destinationSchema": "wh_nw_aggregates", "destinationCatalog": {"columns": [{"name": "Order_ID", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Product_ID", "type": "integer", "scale": 0, "nullable": false, "maxLength": -1, "precision": 32, "description": null}, {"name": "Sum_Quantity", "type": "bigint", "scale": 0, "nullable": true, "maxLength": -1, "precision": 64, "description": null}, {"name": "Row_Count", "type": "bigint", "scale": 0, "nullable": false, "maxLength": -1, "precision": 64, "description": null}], "indexes": [], "description": null, "foreignKeys": [], "constraintCoverage": 1}}], "modelId": "b53fba01-80fb-460b-95e4-279018e88a49", "executionId": "7a6e14d8-be67-4486-a6d9-3d0e861303fb", "validatedAt": "2026-12-15T15:11:55.0623844+00:00", "publicationId": "7a6e14d8-be67-4486-a6d9-3d0e861303fb", "contractVersion": 1, "referenceChecks": [{"source": "wh_nw_aggregates.Dim_Products", "target": "wh_nw_aggregates.Dim_ProductCategories", "members": [{"source": "Category_ID", "target": "Category_ID"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 8, "comparedRows": 77, "distinctKeys": 8}, {"source": "wh_nw_aggregates.Fact_Orders", "target": "wh_nw_aggregates.Dim_Customers", "members": [{"source": "Customer_ID", "target": "Customer_ID"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 53, "comparedRows": 100, "distinctKeys": 53}, {"source": "wh_nw_aggregates.Agg_OrdersMonthly", "target": "wh_nw_aggregates.Dim_Customers", "members": [{"source": "Customer_ID", "target": "Customer_ID"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 53, "comparedRows": 81, "distinctKeys": 53}, {"source": "wh_nw_aggregates.Fact_OrderLines", "target": "wh_nw_aggregates.Fact_Orders", "members": [{"source": "Order_ID", "target": "Order_ID"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 100, "comparedRows": 269, "distinctKeys": 100}, {"source": "wh_nw_aggregates.Fact_OrderLines", "target": "wh_nw_aggregates.Dim_Products", "members": [{"source": "Product_ID", "target": "Product_ID"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 72, "comparedRows": 269, "distinctKeys": 72}, {"source": "wh_nw_aggregates.Agg_OrderLines", "target": "wh_nw_aggregates.Fact_Orders", "members": [{"source": "Order_ID", "target": "Order_ID"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 100, "comparedRows": 269, "distinctKeys": 100}, {"source": "wh_nw_aggregates.Agg_OrderLines", "target": "wh_nw_aggregates.Dim_Products", "members": [{"source": "Product_ID", "target": "Product_ID"}], "nullRows": 0, "orphanRows": 0, "matchedKeys": 72, "comparedRows": 269, "distinctKeys": 72}]}
\.


--
-- Data for Name: Dim_Customers; Type: TABLE DATA; Schema: wh_nw_validated; Owner: -
--

COPY wh_nw_validated."Dim_Customers" ("Customer_ID", "Company_Name", "Country") FROM stdin;
ALFKI	Alfreds Futterkiste	Germany
ANATR	Ana Trujillo Emparedados y helados	Mexico
ANTON	Antonio Moreno Taquería	Mexico
AROUT	Around the Horn	UK
BERGS	Berglunds snabbköp	Sweden
BLAUS	Blauer See Delikatessen	Germany
BLONP	Blondesddsl père et fils	France
BOLID	Bólido Comidas preparadas	Spain
BONAP	Bon app'	France
BOTTM	Bottom-Dollar Markets	Canada
BSBEV	B's Beverages	UK
CACTU	Cactus Comidas para llevar	Argentina
CENTC	Centro comercial Moctezuma	Mexico
CHOPS	Chop-suey Chinese	Switzerland
COMMI	Comércio Mineiro	Brazil
CONSH	Consolidated Holdings	UK
DRACD	Drachenblut Delikatessen	Germany
DUMON	Du monde entier	France
EASTC	Eastern Connection	UK
ERNSH	Ernst Handel	Austria
FAMIA	Familia Arquibaldo	Brazil
FISSA	FISSA Fabrica Inter. Salchichas S.A.	Spain
FOLIG	Folies gourmandes	France
FOLKO	Folk och fä HB	Sweden
FRANK	Frankenversand	Germany
FRANR	France restauration	France
FRANS	Franchi S.p.A.	Italy
FURIB	Furia Bacalhau e Frutos do Mar	Portugal
GALED	Galería del gastrónomo	Spain
GODOS	Godos Cocina Típica	Spain
GOURL	Gourmet Lanchonetes	Brazil
GREAL	Great Lakes Food Market	USA
GROSR	GROSELLA-Restaurante	Venezuela
HANAR	Hanari Carnes	Brazil
HILAA	HILARION-Abastos	Venezuela
HUNGC	Hungry Coyote Import Store	USA
HUNGO	Hungry Owl All-Night Grocers	Ireland
ISLAT	Island Trading	UK
KOENE	Königlich Essen	Germany
LACOR	La corne d'abondance	France
LAMAI	La maison d'Asie	France
LAUGB	Laughing Bacchus Wine Cellars	Canada
LAZYK	Lazy K Kountry Store	USA
LEHMS	Lehmanns Marktstand	Germany
LETSS	Let's Stop N Shop	USA
LILAS	LILA-Supermercado	Venezuela
LINOD	LINO-Delicateses	Venezuela
LONEP	Lonesome Pine Restaurant	USA
MAGAA	Magazzini Alimentari Riuniti	Italy
MAISD	Maison Dewey	Belgium
MEREP	Mère Paillarde	Canada
MORGK	Morgenstern Gesundkost	Germany
NORTS	North/South	UK
OCEAN	Océano Atlántico Ltda.	Argentina
OLDWO	Old World Delicatessen	USA
OTTIK	Ottilies Käseladen	Germany
PARIS	Paris spécialités	France
PERIC	Pericles Comidas clásicas	Mexico
PICCO	Piccolo und mehr	Austria
PRINI	Princesa Isabel Vinhos	Portugal
QUEDE	Que Delícia	Brazil
QUEEN	Queen Cozinha	Brazil
QUICK	QUICK-Stop	Germany
RANCH	Rancho grande	Argentina
RATTC	Rattlesnake Canyon Grocery	USA
REGGC	Reggiani Caseifici	Italy
RICAR	Ricardo Adocicados	Brazil
RICSU	Richter Supermarkt	Switzerland
ROMEY	Romero y tomillo	Spain
SANTG	Santé Gourmet	Norway
SAVEA	Save-a-lot Markets	USA
SEVES	Seven Seas Imports	UK
SIMOB	Simons bistro	Denmark
SPECD	Spécialités du monde	France
SPLIR	Split Rail Beer & Ale	USA
SUPRD	Suprêmes délices	Belgium
THEBI	The Big Cheese	USA
THECR	The Cracker Box	USA
TOMSP	Toms Spezialitäten	Germany
TORTU	Tortuga Restaurante	Mexico
TRADH	Tradição Hipermercados	Brazil
TRAIH	Trail's Head Gourmet Provisioners	USA
VAFFE	Vaffeljernet	Denmark
VALON	IT	\N
VICTE	Victuailles en stock	France
VINET	Vins et alcools Chevalier	France
Val2 	IT	\N
WANDK	Die Wandernde Kuh	Germany
WARTH	Wartian Herkku	Finland
WELLI	Wellington Importadora	Brazil
WHITC	White Clover Markets	USA
WILMK	Wilman Kala	Finland
WOLZA	Wolski  Zajazd	Poland
\.


--
-- Data for Name: Dim_ProductCategories; Type: TABLE DATA; Schema: wh_nw_validated; Owner: -
--

COPY wh_nw_validated."Dim_ProductCategories" ("Category_ID", "Category_Name") FROM stdin;
1	Beverages
2	Condiments
3	Confections
4	Dairy Products
5	Grains/Cereals
6	Meat/Poultry
7	Produce
8	Seafood
\.


--
-- Data for Name: Dim_Products; Type: TABLE DATA; Schema: wh_nw_validated; Owner: -
--

COPY wh_nw_validated."Dim_Products" ("Product_ID", "Product_Name", "Category_ID", "Unit_Price") FROM stdin;
1	Chai	1	18.0000000000
2	Chang	1	19.0000000000
3	Aniseed Syrup	2	10.0000000000
4	Chef Anton's Cajun Seasoning	2	22.0000000000
5	Chef Anton's Gumbo Mix	2	21.3500000000
6	Grandma's Boysenberry Spread	2	25.0000000000
7	Uncle Bob's Organic Dried Pears	7	30.0000000000
8	Northwoods Cranberry Sauce	2	40.0000000000
9	Mishi Kobe Niku	6	97.0000000000
10	Ikura	8	31.0000000000
11	Queso Cabrales	4	21.0000000000
12	Queso Manchego La Pastora	4	38.0000000000
13	Konbu	8	6.0000000000
14	Tofu	7	23.2500000000
15	Genen Shouyu	2	15.5000000000
16	Pavlova	3	17.4500000000
17	Alice Mutton	6	39.0000000000
18	Carnarvon Tigers	8	62.5000000000
19	Teatime Chocolate Biscuits	3	9.2000000000
20	Sir Rodney's Marmalade	3	81.0000000000
21	Sir Rodney's Scones	3	10.0000000000
22	Gustaf's Knäckebröd	5	21.0000000000
23	Tunnbröd	5	9.0000000000
24	Guaraná Fantástica	1	4.5000000000
25	NuNuCa Nuß-Nougat-Creme	3	14.0000000000
26	Gumbär Gummibärchen	3	31.2300000000
27	Schoggi Schokolade	3	43.9000000000
28	Rössle Sauerkraut	7	45.6000000000
29	Thüringer Rostbratwurst	6	123.7900000000
30	Nord-Ost Matjeshering	8	25.8900000000
31	Gorgonzola Telino	4	12.5000000000
32	Mascarpone Fabioli	4	32.0000000000
33	Geitost	4	2.5000000000
34	Sasquatch Ale	1	14.0000000000
35	Steeleye Stout	1	18.0000000000
36	Inlagd Sill	8	19.0000000000
37	Gravad lax	8	26.0000000000
38	Côte de Blaye	1	263.5000000000
39	Chartreuse verte	1	18.0000000000
40	Boston Crab Meat	8	18.4000000000
41	Jack's New England Clam Chowder	8	9.6500000000
42	Singaporean Hokkien Fried Mee	5	14.0000000000
43	Ipoh Coffee	1	46.0000000000
44	Gula Malacca	2	19.4500000000
45	Rogede sild	8	9.5000000000
46	Spegesild	8	12.0000000000
47	Zaanse koeken	3	9.5000000000
48	Chocolade	3	12.7500000000
49	Maxilaku	3	20.0000000000
50	Valkoinen suklaa	3	16.2500000000
51	Manjimup Dried Apples	7	53.0000000000
52	Filo Mix	5	7.0000000000
53	Perth Pasties	6	32.8000000000
54	Tourtière	6	7.4500000000
55	Pâté chinois	6	24.0000000000
56	Gnocchi di nonna Alice	5	38.0000000000
57	Ravioli Angelo	5	19.5000000000
58	Escargots de Bourgogne	8	13.2500000000
59	Raclette Courdavault	4	55.0000000000
60	Camembert Pierrot	4	34.0000000000
61	Sirop d'érable	2	28.5000000000
62	Tarte au sucre	3	49.3000000000
63	Vegie-spread	2	43.9000000000
64	Wimmers gute Semmelknödel	5	33.2500000000
65	Louisiana Fiery Hot Pepper Sauce	2	21.0500000000
66	Louisiana Hot Spiced Okra	2	17.0000000000
67	Laughing Lumberjack Lager	1	14.0000000000
68	Scottish Longbreads	3	12.5000000000
69	Gudbrandsdalsost	4	36.0000000000
70	Outback Lager	1	15.0000000000
71	Flotemysost	4	21.5000000000
72	Mozzarella di Giovanni	4	34.8000000000
73	Röd Kaviar	8	15.0000000000
74	Longlife Tofu	7	10.0000000000
75	Rhönbräu Klosterbier	1	7.7500000000
76	Lakkalikööri	1	18.0000000000
77	Original Frankfurter grüne Soße	2	13.0000000000
\.


--
-- Data for Name: Fact_OrderLines; Type: TABLE DATA; Schema: wh_nw_validated; Owner: -
--

COPY wh_nw_validated."Fact_OrderLines" ("Order_ID", "Product_ID", "Unit_Price", "Quantity", "Discount") FROM stdin;
10248	11	14.0000000000	12	0.0000000000
10248	42	9.8000000000	10	0.0000000000
10248	72	34.8000000000	5	0.0000000000
10249	14	18.6000000000	9	0.0000000000
10249	51	42.4000000000	40	0.0000000000
10250	41	7.7000000000	10	0.0000000000
10250	51	42.4000000000	35	0.1500000000
10250	65	16.8000000000	15	0.1500000000
10251	22	16.8000000000	6	0.0500000000
10251	57	15.6000000000	15	0.0500000000
10251	65	16.8000000000	20	0.0000000000
10252	20	64.8000000000	40	0.0500000000
10252	33	2.0000000000	25	0.0500000000
10252	60	27.2000000000	40	0.0000000000
10253	31	10.0000000000	20	0.0000000000
10253	39	14.4000000000	42	0.0000000000
10253	49	16.0000000000	40	0.0000000000
10254	24	3.6000000000	15	0.1500000000
10254	55	19.2000000000	21	0.1500000000
10254	74	8.0000000000	21	0.0000000000
10255	2	15.2000000000	20	0.0000000000
10255	16	13.9000000000	35	0.0000000000
10255	36	15.2000000000	25	0.0000000000
10255	59	44.0000000000	30	0.0000000000
10256	53	26.2000000000	15	0.0000000000
10256	77	10.4000000000	12	0.0000000000
10257	27	35.1000000000	25	0.0000000000
10257	39	14.4000000000	6	0.0000000000
10257	77	10.4000000000	15	0.0000000000
10258	2	15.2000000000	50	0.2000000000
10258	5	17.0000000000	65	0.2000000000
10258	32	25.6000000000	6	0.2000000000
10259	21	8.0000000000	10	0.0000000000
10259	37	20.8000000000	1	0.0000000000
10260	41	7.7000000000	16	0.2500000000
10260	57	15.6000000000	50	0.0000000000
10260	62	39.4000000000	15	0.2500000000
10260	70	12.0000000000	21	0.2500000000
10261	21	8.0000000000	20	0.0000000000
10261	35	14.4000000000	20	0.0000000000
10262	5	17.0000000000	12	0.2000000000
10262	7	24.0000000000	15	0.0000000000
10262	56	30.4000000000	2	0.0000000000
10263	16	13.9000000000	60	0.2500000000
10263	24	3.6000000000	28	0.0000000000
10263	30	20.7000000000	60	0.2500000000
10263	74	8.0000000000	36	0.2500000000
10264	2	15.2000000000	35	0.0000000000
10264	41	7.7000000000	25	0.1500000000
10265	17	31.2000000000	30	0.0000000000
10265	70	12.0000000000	20	0.0000000000
10266	12	30.4000000000	12	0.0500000000
10267	40	14.7000000000	50	0.0000000000
10267	59	44.0000000000	70	0.1500000000
10267	76	14.4000000000	15	0.1500000000
10268	29	99.0000000000	10	0.0000000000
10268	72	27.8000000000	4	0.0000000000
10269	33	2.0000000000	60	0.0500000000
10269	72	27.8000000000	20	0.0500000000
10270	36	15.2000000000	30	0.0000000000
10270	43	36.8000000000	25	0.0000000000
10271	33	2.0000000000	24	0.0000000000
10272	20	64.8000000000	6	0.0000000000
10272	31	10.0000000000	40	0.0000000000
10272	72	27.8000000000	24	0.0000000000
10273	10	24.8000000000	24	0.0500000000
10273	31	10.0000000000	15	0.0500000000
10273	33	2.0000000000	20	0.0000000000
10273	40	14.7000000000	60	0.0500000000
10273	76	14.4000000000	33	0.0500000000
10274	71	17.2000000000	20	0.0000000000
10274	72	27.8000000000	7	0.0000000000
10275	24	3.6000000000	12	0.0500000000
10275	59	44.0000000000	6	0.0500000000
10276	10	24.8000000000	15	0.0000000000
10276	13	4.8000000000	10	0.0000000000
10277	28	36.4000000000	20	0.0000000000
10277	62	39.4000000000	12	0.0000000000
10278	44	15.5000000000	16	0.0000000000
10278	59	44.0000000000	15	0.0000000000
10278	63	35.1000000000	8	0.0000000000
10278	73	12.0000000000	25	0.0000000000
10279	17	31.2000000000	15	0.2500000000
10280	24	3.6000000000	12	0.0000000000
10280	55	19.2000000000	20	0.0000000000
10280	75	6.2000000000	30	0.0000000000
10281	19	7.3000000000	1	0.0000000000
10281	24	3.6000000000	6	0.0000000000
10281	35	14.4000000000	4	0.0000000000
10282	30	20.7000000000	6	0.0000000000
10282	57	15.6000000000	2	0.0000000000
10283	15	12.4000000000	20	0.0000000000
10283	19	7.3000000000	18	0.0000000000
10283	60	27.2000000000	35	0.0000000000
10283	72	27.8000000000	3	0.0000000000
10284	27	35.1000000000	15	0.2500000000
10284	44	15.5000000000	21	0.0000000000
10284	60	27.2000000000	20	0.2500000000
10284	67	11.2000000000	5	0.2500000000
10285	1	14.4000000000	45	0.2000000000
10285	40	14.7000000000	40	0.2000000000
10285	53	26.2000000000	36	0.2000000000
10286	35	14.4000000000	100	0.0000000000
10286	62	39.4000000000	40	0.0000000000
10287	16	13.9000000000	40	0.1500000000
10287	34	11.2000000000	20	0.0000000000
10287	46	9.6000000000	15	0.1500000000
10288	54	5.9000000000	10	0.1000000000
10288	68	10.0000000000	3	0.1000000000
10289	3	8.0000000000	30	0.0000000000
10289	64	26.6000000000	9	0.0000000000
10290	5	17.0000000000	20	0.0000000000
10290	29	99.0000000000	15	0.0000000000
10290	49	16.0000000000	15	0.0000000000
10290	77	10.4000000000	10	0.0000000000
10291	13	4.8000000000	20	0.1000000000
10291	44	15.5000000000	24	0.1000000000
10291	51	42.4000000000	2	0.1000000000
10292	20	64.8000000000	20	0.0000000000
10293	18	50.0000000000	12	0.0000000000
10293	24	3.6000000000	10	0.0000000000
10293	63	35.1000000000	5	0.0000000000
10293	75	6.2000000000	6	0.0000000000
10294	1	14.4000000000	18	0.0000000000
10294	17	31.2000000000	15	0.0000000000
10294	43	36.8000000000	15	0.0000000000
10294	60	27.2000000000	21	0.0000000000
10294	75	6.2000000000	6	0.0000000000
10295	56	30.4000000000	4	0.0000000000
10296	11	16.8000000000	12	0.0000000000
10296	16	13.9000000000	30	0.0000000000
10296	69	28.8000000000	15	0.0000000000
10297	39	14.4000000000	60	0.0000000000
10297	72	27.8000000000	20	0.0000000000
10298	2	15.2000000000	40	0.0000000000
10298	36	15.2000000000	40	0.2500000000
10298	59	44.0000000000	30	0.2500000000
10298	62	39.4000000000	15	0.0000000000
10299	19	7.3000000000	15	0.0000000000
10299	70	12.0000000000	20	0.0000000000
10300	66	13.6000000000	30	0.0000000000
10300	68	10.0000000000	20	0.0000000000
10301	40	14.7000000000	10	0.0000000000
10301	56	30.4000000000	20	0.0000000000
10302	17	31.2000000000	40	0.0000000000
10302	28	36.4000000000	28	0.0000000000
10302	43	36.8000000000	12	0.0000000000
10303	40	14.7000000000	40	0.1000000000
10303	65	16.8000000000	30	0.1000000000
10303	68	10.0000000000	15	0.1000000000
10304	49	16.0000000000	30	0.0000000000
10304	59	44.0000000000	10	0.0000000000
10304	71	17.2000000000	2	0.0000000000
10305	18	50.0000000000	25	0.1000000000
10305	29	99.0000000000	25	0.1000000000
10305	39	14.4000000000	30	0.1000000000
10306	30	20.7000000000	10	0.0000000000
10306	53	26.2000000000	10	0.0000000000
10306	54	5.9000000000	5	0.0000000000
10307	62	39.4000000000	10	0.0000000000
10307	68	10.0000000000	3	0.0000000000
10308	69	28.8000000000	1	0.0000000000
10308	70	12.0000000000	5	0.0000000000
10309	4	17.6000000000	20	0.0000000000
10309	6	20.0000000000	30	0.0000000000
10309	42	11.2000000000	2	0.0000000000
10309	43	36.8000000000	20	0.0000000000
10309	71	17.2000000000	3	0.0000000000
10310	16	13.9000000000	10	0.0000000000
10310	62	39.4000000000	5	0.0000000000
10311	42	11.2000000000	6	0.0000000000
10311	69	28.8000000000	7	0.0000000000
10312	28	36.4000000000	4	0.0000000000
10312	43	36.8000000000	24	0.0000000000
10312	53	26.2000000000	20	0.0000000000
10312	75	6.2000000000	10	0.0000000000
10313	36	15.2000000000	12	0.0000000000
10314	32	25.6000000000	40	0.1000000000
10314	58	10.6000000000	30	0.1000000000
10314	62	39.4000000000	25	0.1000000000
10315	34	11.2000000000	14	0.0000000000
10315	70	12.0000000000	30	0.0000000000
10316	41	7.7000000000	10	0.0000000000
10316	62	39.4000000000	70	0.0000000000
10317	1	14.4000000000	20	0.0000000000
10318	41	7.7000000000	20	0.0000000000
10318	76	14.4000000000	6	0.0000000000
10319	17	31.2000000000	8	0.0000000000
10319	28	36.4000000000	14	0.0000000000
10319	76	14.4000000000	30	0.0000000000
10320	71	17.2000000000	30	0.0000000000
10321	35	14.4000000000	10	0.0000000000
10322	52	5.6000000000	20	0.0000000000
10323	15	12.4000000000	5	0.0000000000
10323	25	11.2000000000	4	0.0000000000
10323	39	14.4000000000	4	0.0000000000
10324	16	13.9000000000	21	0.1500000000
10324	35	14.4000000000	70	0.1500000000
10324	46	9.6000000000	30	0.0000000000
10324	59	44.0000000000	40	0.1500000000
10324	63	35.1000000000	80	0.1500000000
10325	6	20.0000000000	6	0.0000000000
10325	13	4.8000000000	12	0.0000000000
10325	14	18.6000000000	9	0.0000000000
10325	31	10.0000000000	4	0.0000000000
10325	72	27.8000000000	40	0.0000000000
10326	4	17.6000000000	24	0.0000000000
10326	57	15.6000000000	16	0.0000000000
10326	75	6.2000000000	50	0.0000000000
10327	2	15.2000000000	25	0.2000000000
10327	11	16.8000000000	50	0.2000000000
10327	30	20.7000000000	35	0.2000000000
10327	58	10.6000000000	30	0.2000000000
10328	59	44.0000000000	9	0.0000000000
10328	65	16.8000000000	40	0.0000000000
10328	68	10.0000000000	10	0.0000000000
10329	19	7.3000000000	10	0.0500000000
10329	30	20.7000000000	8	0.0500000000
10329	38	210.8000000000	20	0.0500000000
10329	56	30.4000000000	12	0.0500000000
10330	26	24.9000000000	50	0.1500000000
10330	72	27.8000000000	25	0.1500000000
10331	54	5.9000000000	15	0.0000000000
10332	18	50.0000000000	40	0.2000000000
10332	42	11.2000000000	10	0.2000000000
10332	47	7.6000000000	16	0.2000000000
10333	14	18.6000000000	10	0.0000000000
10333	21	8.0000000000	10	0.1000000000
10333	71	17.2000000000	40	0.1000000000
10334	52	5.6000000000	8	0.0000000000
10334	68	10.0000000000	10	0.0000000000
10335	2	15.2000000000	7	0.2000000000
10335	31	10.0000000000	25	0.2000000000
10335	32	25.6000000000	6	0.2000000000
10335	51	42.4000000000	48	0.2000000000
10336	4	17.6000000000	18	0.1000000000
10337	23	7.2000000000	40	0.0000000000
10337	26	24.9000000000	24	0.0000000000
10337	36	15.2000000000	20	0.0000000000
10337	37	20.8000000000	28	0.0000000000
10337	72	27.8000000000	25	0.0000000000
10338	17	31.2000000000	20	0.0000000000
10338	30	20.7000000000	15	0.0000000000
10339	4	17.6000000000	10	0.0000000000
10339	17	31.2000000000	70	0.0500000000
10339	62	39.4000000000	28	0.0000000000
10340	18	50.0000000000	20	0.0500000000
10340	41	7.7000000000	12	0.0500000000
10340	43	36.8000000000	40	0.0500000000
10341	33	2.0000000000	8	0.0000000000
10341	59	44.0000000000	9	0.1500000000
10342	2	15.2000000000	24	0.2000000000
10342	31	10.0000000000	56	0.2000000000
10342	36	15.2000000000	40	0.2000000000
10342	55	19.2000000000	40	0.2000000000
10343	64	26.6000000000	50	0.0000000000
10343	68	10.0000000000	4	0.0500000000
10343	76	14.4000000000	15	0.0000000000
10344	4	17.6000000000	35	0.0000000000
10344	8	32.0000000000	70	0.2500000000
10345	8	32.0000000000	70	0.0000000000
10345	19	7.3000000000	80	0.0000000000
10345	42	11.2000000000	9	0.0000000000
10346	17	31.2000000000	36	0.1000000000
10346	56	30.4000000000	20	0.0000000000
10347	25	11.2000000000	10	0.0000000000
10347	39	14.4000000000	50	0.1500000000
10347	40	14.7000000000	4	0.0000000000
10347	75	6.2000000000	6	0.1500000000
\.


--
-- Data for Name: Fact_Orders; Type: TABLE DATA; Schema: wh_nw_validated; Owner: -
--

COPY wh_nw_validated."Fact_Orders" ("Order_ID", "Customer_ID", "Order_Date", "Freight") FROM stdin;
10248	VINET	2016-07-04 00:00:00	16.7500000000
10249	TOMSP	2016-07-05 00:00:00	22.2500000000
10250	HANAR	2016-07-08 00:00:00	25.0000000000
10251	VICTE	2016-07-08 00:00:00	20.2500000000
10252	SUPRD	2016-07-09 00:00:00	36.2500000000
10253	HANAR	2016-07-10 00:00:00	35.5000000000
10254	CHOPS	2016-07-11 00:00:00	24.2500000000
10255	RICSU	2016-07-12 00:00:00	37.5000000000
10256	WELLI	2016-07-15 00:00:00	16.7500000000
10257	HILAA	2016-07-16 00:00:00	21.5000000000
10258	ERNSH	2016-07-17 00:00:00	40.2500000000
10259	CENTC	2016-07-18 00:00:00	12.7500000000
10260	OTTIK	2016-07-19 00:00:00	35.5000000000
10261	QUEDE	2016-07-19 00:00:00	20.0000000000
10262	RATTC	2016-07-22 00:00:00	17.2500000000
10263	ERNSH	2016-07-23 00:00:00	56.0000000000
10264	FOLKO	2016-07-24 00:00:00	25.0000000000
10265	BLONP	2016-07-25 00:00:00	22.5000000000
10266	WARTH	2016-07-26 00:00:00	13.0000000000
10267	FRANK	2016-07-29 00:00:00	43.7500000000
10268	GROSR	2016-07-30 00:00:00	13.5000000000
10269	WHITC	2016-07-31 00:00:00	30.0000000000
10270	WARTH	2016-08-01 00:00:00	23.7500000000
10271	SPLIR	2016-08-01 00:00:00	16.0000000000
10272	RATTC	2016-08-02 00:00:00	27.5000000000
10273	QUICK	2016-08-05 00:00:00	48.0000000000
10274	VINET	2016-08-06 00:00:00	16.7500000000
10275	MAGAA	2016-08-07 00:00:00	14.5000000000
10276	TORTU	2016-08-08 00:00:00	16.2500000000
10277	MORGK	2016-08-09 00:00:00	18.0000000000
10278	BERGS	2016-08-12 00:00:00	26.0000000000
10279	LEHMS	2016-08-13 00:00:00	13.7500000000
10280	BERGS	2016-08-14 00:00:00	25.5000000000
10281	ROMEY	2016-08-14 00:00:00	12.7500000000
10282	ROMEY	2016-08-15 00:00:00	12.0000000000
10283	LILAS	2016-08-16 00:00:00	29.0000000000
10284	LEHMS	2016-08-19 00:00:00	25.2500000000
10285	QUICK	2016-08-20 00:00:00	40.2500000000
10286	QUICK	2016-08-21 00:00:00	45.0000000000
10287	RICAR	2016-08-22 00:00:00	28.7500000000
10288	REGGC	2016-08-23 00:00:00	13.2500000000
10289	BSBEV	2016-08-26 00:00:00	19.7500000000
10290	COMMI	2016-08-27 00:00:00	25.0000000000
10291	QUEDE	2016-08-27 00:00:00	21.5000000000
10292	TRADH	2016-08-28 00:00:00	15.0000000000
10293	TORTU	2016-08-29 00:00:00	18.2500000000
10294	RATTC	2016-08-30 00:00:00	28.7500000000
10295	VINET	2016-09-02 00:00:00	11.0000000000
10296	LILAS	2016-09-03 00:00:00	24.2500000000
10297	BLONP	2016-09-04 00:00:00	30.0000000000
10298	HUNGO	2016-09-05 00:00:00	41.2500000000
10299	RICAR	2016-09-06 00:00:00	18.7500000000
10300	MAGAA	2016-09-09 00:00:00	22.5000000000
10301	WANDK	2016-09-09 00:00:00	17.5000000000
10302	SUPRD	2016-09-10 00:00:00	30.0000000000
10303	GODOS	2016-09-11 00:00:00	31.2500000000
10304	TORTU	2016-09-12 00:00:00	20.5000000000
10305	OLDWO	2016-09-13 00:00:00	30.0000000000
10306	ROMEY	2016-09-16 00:00:00	16.2500000000
10307	LONEP	2016-09-17 00:00:00	13.2500000000
10308	ANATR	2016-09-18 00:00:00	11.5000000000
10309	HUNGO	2016-09-19 00:00:00	28.7500000000
10310	THEBI	2016-09-20 00:00:00	13.7500000000
10311	DUMON	2016-09-20 00:00:00	13.2500000000
10312	WANDK	2016-09-23 00:00:00	24.5000000000
10313	QUICK	2016-09-24 00:00:00	13.0000000000
10314	RATTC	2016-09-25 00:00:00	33.7500000000
10315	ISLAT	2016-09-26 00:00:00	21.0000000000
10316	RATTC	2016-09-27 00:00:00	30.0000000000
10317	LONEP	2016-09-30 00:00:00	15.0000000000
10318	ISLAT	2016-10-01 00:00:00	16.5000000000
10319	TORTU	2016-10-02 00:00:00	23.0000000000
10320	WARTH	2016-10-03 00:00:00	17.5000000000
10321	ISLAT	2016-10-03 00:00:00	12.5000000000
10322	PERIC	2016-10-04 00:00:00	15.0000000000
10323	KOENE	2016-10-07 00:00:00	13.2500000000
10324	SAVEA	2016-10-08 00:00:00	70.2500000000
10325	KOENE	2016-10-09 00:00:00	27.7500000000
10326	BOLID	2016-10-10 00:00:00	32.5000000000
10327	FOLKO	2016-10-11 00:00:00	45.0000000000
10328	FURIB	2016-10-14 00:00:00	24.7500000000
10329	SPLIR	2016-10-15 00:00:00	22.5000000000
10330	LILAS	2016-10-16 00:00:00	28.7500000000
10331	BONAP	2016-10-16 00:00:00	13.7500000000
10332	MEREP	2016-10-17 00:00:00	26.5000000000
10333	WARTH	2016-10-18 00:00:00	25.0000000000
10334	VICTE	2016-10-21 00:00:00	14.5000000000
10335	HUNGO	2016-10-22 00:00:00	31.5000000000
10336	PRINI	2016-10-23 00:00:00	14.5000000000
10337	FRANK	2016-10-24 00:00:00	44.2500000000
10338	OLDWO	2016-10-25 00:00:00	18.7500000000
10339	MEREP	2016-10-28 00:00:00	37.0000000000
10340	BONAP	2016-10-29 00:00:00	28.0000000000
10341	SIMOB	2016-10-29 00:00:00	14.2500000000
10342	FRANK	2016-10-30 00:00:00	50.0000000000
10343	LEHMS	2016-10-31 00:00:00	27.2500000000
10344	WHITC	2016-11-01 00:00:00	36.2500000000
10345	QUICK	2016-11-04 00:00:00	49.7500000000
10346	RATTC	2016-11-05 00:00:00	24.0000000000
10347	FAMIA	2016-11-06 00:00:00	27.5000000000
\.


--
-- Data for Name: Fact_PaymentEvents; Type: TABLE DATA; Schema: wh_payments; Owner: -
--

COPY wh_payments."Fact_PaymentEvents" ("Event_ID", "Payment_Amount", "Business_Day", "Update_Sequence", "Label") FROM stdin;
3	-2.50	2025-01-02 00:00:00	3	West
1	14.00	2025-01-01 00:00:00	4	North
4	7.50	2024-01-01 00:00:00	5	East
5	6.50	2026-01-01 00:00:00	7	Rejected test
6	6.50	2026-01-01 00:00:00	8	New
2	12.50	2025-01-01 00:00:00	10	Old
8	0.00	2026-01-05 00:00:00	11	Zero
7	-6.00	2024-03-01 00:00:00	12	Refund
9	8.00	2023-01-01 00:00:00	13	Final
\.


--
-- Data for Name: Fact_StateArrestStatistics1973; Type: TABLE DATA; Schema: wh_state_rates; Owner: -
--

COPY wh_state_rates."Fact_StateArrestStatistics1973" ("State", "Murder_Arrests_per_100k", "Assault_Arrests_per_100k", "Urban_Population_Share", "Rape_Arrests_per_100k") FROM stdin;
Alabama	13.2	236	58	21.2
Alaska	10.0	263	48	44.5
Arizona	8.1	294	80	31.0
Arkansas	8.8	190	50	19.5
California	9.0	276	91	40.6
Colorado	7.9	204	78	38.7
Connecticut	3.3	110	77	11.1
Delaware	5.9	238	72	15.8
Florida	15.4	335	80	31.9
Georgia	17.4	211	60	25.8
Hawaii	5.3	46	83	20.2
Idaho	2.6	120	54	14.2
Illinois	10.4	249	83	24.0
Indiana	7.2	113	65	21.0
Iowa	2.2	56	57	11.3
Kansas	6.0	115	66	18.0
Kentucky	9.7	109	52	16.3
Louisiana	15.4	249	66	22.2
Maine	2.1	83	51	7.8
Maryland	11.3	300	67	27.8
Massachusetts	4.4	149	85	16.3
Michigan	12.1	255	74	35.1
Minnesota	2.7	72	66	14.9
Mississippi	16.1	259	44	17.1
Missouri	9.0	178	70	28.2
Montana	6.0	109	53	16.4
Nebraska	4.3	102	62	16.5
Nevada	12.2	252	81	46.0
New Hampshire	2.1	57	56	9.5
New Jersey	7.4	159	89	18.8
New Mexico	11.4	285	70	32.1
New York	11.1	254	86	26.1
North Carolina	13.0	337	45	16.1
North Dakota	0.8	45	44	7.3
Ohio	7.3	120	75	21.4
Oklahoma	6.6	151	68	20.0
Oregon	4.9	159	67	29.3
Pennsylvania	6.3	106	72	14.9
Rhode Island	3.4	174	87	8.3
South Carolina	14.4	279	48	22.5
South Dakota	3.8	86	45	12.8
Tennessee	13.2	188	59	26.9
Texas	12.7	201	80	25.5
Utah	3.2	120	80	22.9
Vermont	2.2	48	32	11.2
Virginia	8.5	156	63	20.7
Washington	4.0	145	73	26.2
West Virginia	5.7	81	39	9.3
Wisconsin	2.6	53	66	10.8
Wyoming	6.8	161	60	15.6
\.


--
-- Data for Name: Bridge_EmployeeTerritoryAssignments; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Bridge_EmployeeTerritoryAssignments" ("Employee_ID", "Territory_ID") FROM stdin;
9	03049
4	27511
7	95008
6	85251
8	44122
7	60601
7	94105
7	80202
3	33607
5	07960
9	48084
8	19428
6	98004
2	01833
2	01581
6	85014
9	55439
5	10038
9	48075
5	10019
8	53404
9	03801
2	02184
5	14450
5	11747
2	02116
3	32859
7	80909
7	90405
9	48304
3	31406
2	01730
6	98104
5	02903
5	08837
3	30346
8	45839
4	27403
1	19713
7	95060
7	60179
2	02139
6	98052
9	55113
7	95054
4	20852
1	06897
7	94025
2	40222
\.


--
-- Data for Name: Dim_Categories; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Dim_Categories" ("Category_ID", "Category_Name") FROM stdin;
1	Beverages
2	Condiments
3	Confections
4	Dairy Products
5	Grains/Cereals
6	Meat/Poultry
7	Produce
8	Seafood
\.


--
-- Data for Name: Dim_Customers; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Dim_Customers" ("Customer_ID", "Company_Name", "Country") FROM stdin;
ALFKI	Alfreds Futterkiste	Germany
ANATR	Ana Trujillo Emparedados y helados	Mexico
ANTON	Antonio Moreno Taquería	Mexico
AROUT	Around the Horn	UK
BERGS	Berglunds snabbköp	Sweden
BLAUS	Blauer See Delikatessen	Germany
BLONP	Blondesddsl père et fils	France
BOLID	Bólido Comidas preparadas	Spain
BONAP	Bon app'	France
BOTTM	Bottom-Dollar Markets	Canada
BSBEV	B's Beverages	UK
CACTU	Cactus Comidas para llevar	Argentina
CENTC	Centro comercial Moctezuma	Mexico
CHOPS	Chop-suey Chinese	Switzerland
COMMI	Comércio Mineiro	Brazil
CONSH	Consolidated Holdings	UK
DRACD	Drachenblut Delikatessen	Germany
DUMON	Du monde entier	France
EASTC	Eastern Connection	UK
ERNSH	Ernst Handel	Austria
FAMIA	Familia Arquibaldo	Brazil
FISSA	FISSA Fabrica Inter. Salchichas S.A.	Spain
FOLIG	Folies gourmandes	France
FOLKO	Folk och fä HB	Sweden
FRANK	Frankenversand	Germany
FRANR	France restauration	France
FRANS	Franchi S.p.A.	Italy
FURIB	Furia Bacalhau e Frutos do Mar	Portugal
GALED	Galería del gastrónomo	Spain
GODOS	Godos Cocina Típica	Spain
GOURL	Gourmet Lanchonetes	Brazil
GREAL	Great Lakes Food Market	USA
GROSR	GROSELLA-Restaurante	Venezuela
HANAR	Hanari Carnes	Brazil
HILAA	HILARION-Abastos	Venezuela
HUNGC	Hungry Coyote Import Store	USA
HUNGO	Hungry Owl All-Night Grocers	Ireland
ISLAT	Island Trading	UK
KOENE	Königlich Essen	Germany
LACOR	La corne d'abondance	France
LAMAI	La maison d'Asie	France
LAUGB	Laughing Bacchus Wine Cellars	Canada
LAZYK	Lazy K Kountry Store	USA
LEHMS	Lehmanns Marktstand	Germany
LETSS	Let's Stop N Shop	USA
LILAS	LILA-Supermercado	Venezuela
LINOD	LINO-Delicateses	Venezuela
LONEP	Lonesome Pine Restaurant	USA
MAGAA	Magazzini Alimentari Riuniti	Italy
MAISD	Maison Dewey	Belgium
MEREP	Mère Paillarde	Canada
MORGK	Morgenstern Gesundkost	Germany
NORTS	North/South	UK
OCEAN	Océano Atlántico Ltda.	Argentina
OLDWO	Old World Delicatessen	USA
OTTIK	Ottilies Käseladen	Germany
PARIS	Paris spécialités	France
PERIC	Pericles Comidas clásicas	Mexico
PICCO	Piccolo und mehr	Austria
PRINI	Princesa Isabel Vinhos	Portugal
QUEDE	Que Delícia	Brazil
QUEEN	Queen Cozinha	Brazil
QUICK	QUICK-Stop	Germany
RANCH	Rancho grande	Argentina
RATTC	Rattlesnake Canyon Grocery	USA
REGGC	Reggiani Caseifici	Italy
RICAR	Ricardo Adocicados	Brazil
RICSU	Richter Supermarkt	Switzerland
ROMEY	Romero y tomillo	Spain
SANTG	Santé Gourmet	Norway
SAVEA	Save-a-lot Markets	USA
SEVES	Seven Seas Imports	UK
SIMOB	Simons bistro	Denmark
SPECD	Spécialités du monde	France
SPLIR	Split Rail Beer & Ale	USA
SUPRD	Suprêmes délices	Belgium
THEBI	The Big Cheese	USA
THECR	The Cracker Box	USA
TOMSP	Toms Spezialitäten	Germany
TORTU	Tortuga Restaurante	Mexico
TRADH	Tradição Hipermercados	Brazil
TRAIH	Trail's Head Gourmet Provisioners	USA
VAFFE	Vaffeljernet	Denmark
VALON	IT	\N
VICTE	Victuailles en stock	France
VINET	Vins et alcools Chevalier	France
Val2 	IT	\N
WANDK	Die Wandernde Kuh	Germany
WARTH	Wartian Herkku	Finland
WELLI	Wellington Importadora	Brazil
WHITC	White Clover Markets	USA
WILMK	Wilman Kala	Finland
WOLZA	Wolski  Zajazd	Poland
\.


--
-- Data for Name: Dim_Employees; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Dim_Employees" ("Employee_ID", "Title", "Region") FROM stdin;
1	Sales Representative	North America
2	Vice President, Sales	North America
3	Sales Representative	North America
4	Sales Representative	North America
5	Sales Manager	British Isles
6	Sales Representative	British Isles
7	Sales Representative	British Isles
8	Inside Sales Coordinator	North America
9	Sales Representative	British Isles
\.


--
-- Data for Name: Dim_Products; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Dim_Products" ("Product_ID", "Product_Name", "Category_ID", "List_Unit_Price", "Supplier_ID") FROM stdin;
1	Chai	1	18.0000000000	1
2	Chang	1	19.0000000000	1
3	Aniseed Syrup	2	10.0000000000	1
4	Chef Anton's Cajun Seasoning	2	22.0000000000	2
5	Chef Anton's Gumbo Mix	2	21.3500000000	2
6	Grandma's Boysenberry Spread	2	25.0000000000	3
7	Uncle Bob's Organic Dried Pears	7	30.0000000000	3
8	Northwoods Cranberry Sauce	2	40.0000000000	3
9	Mishi Kobe Niku	6	97.0000000000	4
10	Ikura	8	31.0000000000	4
11	Queso Cabrales	4	21.0000000000	5
12	Queso Manchego La Pastora	4	38.0000000000	5
13	Konbu	8	6.0000000000	6
14	Tofu	7	23.2500000000	6
15	Genen Shouyu	2	15.5000000000	6
16	Pavlova	3	17.4500000000	7
17	Alice Mutton	6	39.0000000000	7
18	Carnarvon Tigers	8	62.5000000000	7
19	Teatime Chocolate Biscuits	3	9.2000000000	8
20	Sir Rodney's Marmalade	3	81.0000000000	8
21	Sir Rodney's Scones	3	10.0000000000	8
22	Gustaf's Knäckebröd	5	21.0000000000	9
23	Tunnbröd	5	9.0000000000	9
24	Guaraná Fantástica	1	4.5000000000	10
25	NuNuCa Nuß-Nougat-Creme	3	14.0000000000	11
26	Gumbär Gummibärchen	3	31.2300000000	11
27	Schoggi Schokolade	3	43.9000000000	11
28	Rössle Sauerkraut	7	45.6000000000	12
29	Thüringer Rostbratwurst	6	123.7900000000	12
30	Nord-Ost Matjeshering	8	25.8900000000	13
31	Gorgonzola Telino	4	12.5000000000	14
32	Mascarpone Fabioli	4	32.0000000000	14
33	Geitost	4	2.5000000000	15
34	Sasquatch Ale	1	14.0000000000	16
35	Steeleye Stout	1	18.0000000000	16
36	Inlagd Sill	8	19.0000000000	17
37	Gravad lax	8	26.0000000000	17
38	Côte de Blaye	1	263.5000000000	18
39	Chartreuse verte	1	18.0000000000	18
40	Boston Crab Meat	8	18.4000000000	19
41	Jack's New England Clam Chowder	8	9.6500000000	19
42	Singaporean Hokkien Fried Mee	5	14.0000000000	20
43	Ipoh Coffee	1	46.0000000000	20
44	Gula Malacca	2	19.4500000000	20
45	Rogede sild	8	9.5000000000	21
46	Spegesild	8	12.0000000000	21
47	Zaanse koeken	3	9.5000000000	22
48	Chocolade	3	12.7500000000	22
49	Maxilaku	3	20.0000000000	23
50	Valkoinen suklaa	3	16.2500000000	23
51	Manjimup Dried Apples	7	53.0000000000	24
52	Filo Mix	5	7.0000000000	24
53	Perth Pasties	6	32.8000000000	24
54	Tourtière	6	7.4500000000	25
55	Pâté chinois	6	24.0000000000	25
56	Gnocchi di nonna Alice	5	38.0000000000	26
57	Ravioli Angelo	5	19.5000000000	26
58	Escargots de Bourgogne	8	13.2500000000	27
59	Raclette Courdavault	4	55.0000000000	28
60	Camembert Pierrot	4	34.0000000000	28
61	Sirop d'érable	2	28.5000000000	29
62	Tarte au sucre	3	49.3000000000	29
63	Vegie-spread	2	43.9000000000	7
64	Wimmers gute Semmelknödel	5	33.2500000000	12
65	Louisiana Fiery Hot Pepper Sauce	2	21.0500000000	2
66	Louisiana Hot Spiced Okra	2	17.0000000000	2
67	Laughing Lumberjack Lager	1	14.0000000000	16
68	Scottish Longbreads	3	12.5000000000	8
69	Gudbrandsdalsost	4	36.0000000000	15
70	Outback Lager	1	15.0000000000	7
71	Flotemysost	4	21.5000000000	15
72	Mozzarella di Giovanni	4	34.8000000000	14
73	Röd Kaviar	8	15.0000000000	17
74	Longlife Tofu	7	10.0000000000	4
75	Rhönbräu Klosterbier	1	7.7500000000	12
76	Lakkalikööri	1	18.0000000000	23
77	Original Frankfurter grüne Soße	2	13.0000000000	12
\.


--
-- Data for Name: Dim_Regions; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Dim_Regions" ("Region_ID", "Region_Name") FROM stdin;
1	Eastern
2	Western
3	Northern
4	Southern
\.


--
-- Data for Name: Dim_Shippers; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Dim_Shippers" ("Shipper_ID", "Company_Name") FROM stdin;
1	Speedy Express
2	United Package
3	Federal Shipping
\.


--
-- Data for Name: Dim_Suppliers; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Dim_Suppliers" ("Supplier_ID", "Company_Name", "Country") FROM stdin;
1	Exotic Liquids	UK
2	New Orleans Cajun Delights	USA
3	Grandma Kelly's Homestead	USA
4	Tokyo Traders	Japan
5	Cooperativa de Quesos 'Las Cabras'	Spain
6	Mayumi's	Japan
7	Pavlova, Ltd.	Australia
8	Specialty Biscuits, Ltd.	UK
9	PB Knäckebröd AB	Sweden 
10	Refrescos Americanas LTDA	Brazil
11	Heli Süßwaren GmbH & Co. KG	Germany
12	Plutzer Lebensmittelgroßmärkte AG	Germany
13	Nord-Ost-Fisch Handelsgesellschaft mbH	Germany
14	Formaggi Fortini s.r.l.	Italy
15	Norske Meierier	Norway
16	Bigfoot Breweries	USA
17	Svensk Sjöföda AB	Sweden
18	Aux joyeux ecclésiastiques	France
19	New England Seafood Cannery	USA
20	Leka Trading	Singapore
21	Lyngbysild	Denmark
22	Zaanse Snoepfabriek	Netherlands
23	Karkki Oy	Finland
24	G'day, Mate	Australia
25	Ma Maison	Canada
26	Pasta Buttini s.r.l.	Italy
27	Escargots Nouveaux	France
28	Gai pâturage	France
29	Forêts d'érables	Canada
\.


--
-- Data for Name: Dim_Territories; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Dim_Territories" ("Territory_ID", "Territory_Name", "Region_ID") FROM stdin;
01581	Westboro	1
01730	Bedford	1
01833	Georgetow	1
02116	Boston	1
02139	Cambridge	1
02184	Braintree	1
02903	Providence	1
03049	Hollis	3
03801	Portsmouth	3
06897	Wilton	1
07960	Morristown	1
08837	Edison	1
10019	New York	1
10038	New York	1
11747	Mellvile	1
14450	Fairport	1
19428	Philadelphia	3
19713	Neward	1
20852	Rockville	1
27403	Greensboro	1
27511	Cary	1
29202	Columbia	4
30346	Atlanta	4
31406	Savannah	4
32859	Orlando	4
33607	Tampa	4
40222	Louisville	1
44122	Beachwood	3
45839	Findlay	3
48075	Southfield	3
48084	Troy	3
48304	Bloomfield Hills	3
53404	Racine	3
55113	Roseville	3
55439	Minneapolis	3
60179	Hoffman Estates	2
60601	Chicago	2
72716	Bentonville	4
75234	Dallas	4
78759	Austin	4
80202	Denver	2
80909	Colorado Springs	2
85014	Phoenix	2
85251	Scottsdale	2
90405	Santa Monica	2
94025	Menlo Park	2
94105	San Francisco	2
95008	Campbell	2
95054	Santa Clara	2
95060	Santa Cruz	2
98004	Bellevue	2
98052	Redmond	2
98104	Seattle	2
\.


--
-- Data for Name: Fact_OrderLines; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Fact_OrderLines" ("Order_ID", "Product_ID", "Unit_Price", "Quantity", "Discount") FROM stdin;
10248	11	14.0000000000	12	0.0000000000
10248	42	9.8000000000	10	0.0000000000
10248	72	34.8000000000	5	0.0000000000
10249	14	18.6000000000	9	0.0000000000
10249	51	42.4000000000	40	0.0000000000
10250	41	7.7000000000	10	0.0000000000
10250	51	42.4000000000	35	0.1500000000
10250	65	16.8000000000	15	0.1500000000
10251	22	16.8000000000	6	0.0500000000
10251	57	15.6000000000	15	0.0500000000
10251	65	16.8000000000	20	0.0000000000
10252	20	64.8000000000	40	0.0500000000
10252	33	2.0000000000	25	0.0500000000
10252	60	27.2000000000	40	0.0000000000
10253	31	10.0000000000	20	0.0000000000
10253	39	14.4000000000	42	0.0000000000
10253	49	16.0000000000	40	0.0000000000
10254	24	3.6000000000	15	0.1500000000
10254	55	19.2000000000	21	0.1500000000
10254	74	8.0000000000	21	0.0000000000
10255	2	15.2000000000	20	0.0000000000
10255	16	13.9000000000	35	0.0000000000
10255	36	15.2000000000	25	0.0000000000
10255	59	44.0000000000	30	0.0000000000
10256	53	26.2000000000	15	0.0000000000
10256	77	10.4000000000	12	0.0000000000
10257	27	35.1000000000	25	0.0000000000
10257	39	14.4000000000	6	0.0000000000
10257	77	10.4000000000	15	0.0000000000
10258	2	15.2000000000	50	0.2000000000
10258	5	17.0000000000	65	0.2000000000
10258	32	25.6000000000	6	0.2000000000
10259	21	8.0000000000	10	0.0000000000
10259	37	20.8000000000	1	0.0000000000
10260	41	7.7000000000	16	0.2500000000
10260	57	15.6000000000	50	0.0000000000
10260	62	39.4000000000	15	0.2500000000
10260	70	12.0000000000	21	0.2500000000
10261	21	8.0000000000	20	0.0000000000
10261	35	14.4000000000	20	0.0000000000
10262	5	17.0000000000	12	0.2000000000
10262	7	24.0000000000	15	0.0000000000
10262	56	30.4000000000	2	0.0000000000
10263	16	13.9000000000	60	0.2500000000
10263	24	3.6000000000	28	0.0000000000
10263	30	20.7000000000	60	0.2500000000
10263	74	8.0000000000	36	0.2500000000
10264	2	15.2000000000	35	0.0000000000
10264	41	7.7000000000	25	0.1500000000
10265	17	31.2000000000	30	0.0000000000
10265	70	12.0000000000	20	0.0000000000
10266	12	30.4000000000	12	0.0500000000
10267	40	14.7000000000	50	0.0000000000
10267	59	44.0000000000	70	0.1500000000
10267	76	14.4000000000	15	0.1500000000
10268	29	99.0000000000	10	0.0000000000
10268	72	27.8000000000	4	0.0000000000
10269	33	2.0000000000	60	0.0500000000
10269	72	27.8000000000	20	0.0500000000
10270	36	15.2000000000	30	0.0000000000
10270	43	36.8000000000	25	0.0000000000
10271	33	2.0000000000	24	0.0000000000
10272	20	64.8000000000	6	0.0000000000
10272	31	10.0000000000	40	0.0000000000
10272	72	27.8000000000	24	0.0000000000
10273	10	24.8000000000	24	0.0500000000
10273	31	10.0000000000	15	0.0500000000
10273	33	2.0000000000	20	0.0000000000
10273	40	14.7000000000	60	0.0500000000
10273	76	14.4000000000	33	0.0500000000
10274	71	17.2000000000	20	0.0000000000
10274	72	27.8000000000	7	0.0000000000
10275	24	3.6000000000	12	0.0500000000
10275	59	44.0000000000	6	0.0500000000
10276	10	24.8000000000	15	0.0000000000
10276	13	4.8000000000	10	0.0000000000
10277	28	36.4000000000	20	0.0000000000
10277	62	39.4000000000	12	0.0000000000
10278	44	15.5000000000	16	0.0000000000
10278	59	44.0000000000	15	0.0000000000
10278	63	35.1000000000	8	0.0000000000
10278	73	12.0000000000	25	0.0000000000
10279	17	31.2000000000	15	0.2500000000
10280	24	3.6000000000	12	0.0000000000
10280	55	19.2000000000	20	0.0000000000
10280	75	6.2000000000	30	0.0000000000
10281	19	7.3000000000	1	0.0000000000
10281	24	3.6000000000	6	0.0000000000
10281	35	14.4000000000	4	0.0000000000
10282	30	20.7000000000	6	0.0000000000
10282	57	15.6000000000	2	0.0000000000
10283	15	12.4000000000	20	0.0000000000
10283	19	7.3000000000	18	0.0000000000
10283	60	27.2000000000	35	0.0000000000
10283	72	27.8000000000	3	0.0000000000
10284	27	35.1000000000	15	0.2500000000
10284	44	15.5000000000	21	0.0000000000
10284	60	27.2000000000	20	0.2500000000
10284	67	11.2000000000	5	0.2500000000
10285	1	14.4000000000	45	0.2000000000
10285	40	14.7000000000	40	0.2000000000
10285	53	26.2000000000	36	0.2000000000
10286	35	14.4000000000	100	0.0000000000
10286	62	39.4000000000	40	0.0000000000
10287	16	13.9000000000	40	0.1500000000
10287	34	11.2000000000	20	0.0000000000
10287	46	9.6000000000	15	0.1500000000
10288	54	5.9000000000	10	0.1000000000
10288	68	10.0000000000	3	0.1000000000
10289	3	8.0000000000	30	0.0000000000
10289	64	26.6000000000	9	0.0000000000
10290	5	17.0000000000	20	0.0000000000
10290	29	99.0000000000	15	0.0000000000
10290	49	16.0000000000	15	0.0000000000
10290	77	10.4000000000	10	0.0000000000
10291	13	4.8000000000	20	0.1000000000
10291	44	15.5000000000	24	0.1000000000
10291	51	42.4000000000	2	0.1000000000
10292	20	64.8000000000	20	0.0000000000
10293	18	50.0000000000	12	0.0000000000
10293	24	3.6000000000	10	0.0000000000
10293	63	35.1000000000	5	0.0000000000
10293	75	6.2000000000	6	0.0000000000
10294	1	14.4000000000	18	0.0000000000
10294	17	31.2000000000	15	0.0000000000
10294	43	36.8000000000	15	0.0000000000
10294	60	27.2000000000	21	0.0000000000
10294	75	6.2000000000	6	0.0000000000
10295	56	30.4000000000	4	0.0000000000
10296	11	16.8000000000	12	0.0000000000
10296	16	13.9000000000	30	0.0000000000
10296	69	28.8000000000	15	0.0000000000
10297	39	14.4000000000	60	0.0000000000
10297	72	27.8000000000	20	0.0000000000
10298	2	15.2000000000	40	0.0000000000
10298	36	15.2000000000	40	0.2500000000
10298	59	44.0000000000	30	0.2500000000
10298	62	39.4000000000	15	0.0000000000
10299	19	7.3000000000	15	0.0000000000
10299	70	12.0000000000	20	0.0000000000
10300	66	13.6000000000	30	0.0000000000
10300	68	10.0000000000	20	0.0000000000
10301	40	14.7000000000	10	0.0000000000
10301	56	30.4000000000	20	0.0000000000
10302	17	31.2000000000	40	0.0000000000
10302	28	36.4000000000	28	0.0000000000
10302	43	36.8000000000	12	0.0000000000
10303	40	14.7000000000	40	0.1000000000
10303	65	16.8000000000	30	0.1000000000
10303	68	10.0000000000	15	0.1000000000
10304	49	16.0000000000	30	0.0000000000
10304	59	44.0000000000	10	0.0000000000
10304	71	17.2000000000	2	0.0000000000
10305	18	50.0000000000	25	0.1000000000
10305	29	99.0000000000	25	0.1000000000
10305	39	14.4000000000	30	0.1000000000
10306	30	20.7000000000	10	0.0000000000
10306	53	26.2000000000	10	0.0000000000
10306	54	5.9000000000	5	0.0000000000
10307	62	39.4000000000	10	0.0000000000
10307	68	10.0000000000	3	0.0000000000
10308	69	28.8000000000	1	0.0000000000
10308	70	12.0000000000	5	0.0000000000
10309	4	17.6000000000	20	0.0000000000
10309	6	20.0000000000	30	0.0000000000
10309	42	11.2000000000	2	0.0000000000
10309	43	36.8000000000	20	0.0000000000
10309	71	17.2000000000	3	0.0000000000
10310	16	13.9000000000	10	0.0000000000
10310	62	39.4000000000	5	0.0000000000
10311	42	11.2000000000	6	0.0000000000
10311	69	28.8000000000	7	0.0000000000
10312	28	36.4000000000	4	0.0000000000
10312	43	36.8000000000	24	0.0000000000
10312	53	26.2000000000	20	0.0000000000
10312	75	6.2000000000	10	0.0000000000
10313	36	15.2000000000	12	0.0000000000
10314	32	25.6000000000	40	0.1000000000
10314	58	10.6000000000	30	0.1000000000
10314	62	39.4000000000	25	0.1000000000
10315	34	11.2000000000	14	0.0000000000
10315	70	12.0000000000	30	0.0000000000
10316	41	7.7000000000	10	0.0000000000
10316	62	39.4000000000	70	0.0000000000
10317	1	14.4000000000	20	0.0000000000
10318	41	7.7000000000	20	0.0000000000
10318	76	14.4000000000	6	0.0000000000
10319	17	31.2000000000	8	0.0000000000
10319	28	36.4000000000	14	0.0000000000
10319	76	14.4000000000	30	0.0000000000
10320	71	17.2000000000	30	0.0000000000
10321	35	14.4000000000	10	0.0000000000
10322	52	5.6000000000	20	0.0000000000
10323	15	12.4000000000	5	0.0000000000
10323	25	11.2000000000	4	0.0000000000
10323	39	14.4000000000	4	0.0000000000
10324	16	13.9000000000	21	0.1500000000
10324	35	14.4000000000	70	0.1500000000
10324	46	9.6000000000	30	0.0000000000
10324	59	44.0000000000	40	0.1500000000
10324	63	35.1000000000	80	0.1500000000
10325	6	20.0000000000	6	0.0000000000
10325	13	4.8000000000	12	0.0000000000
10325	14	18.6000000000	9	0.0000000000
10325	31	10.0000000000	4	0.0000000000
10325	72	27.8000000000	40	0.0000000000
10326	4	17.6000000000	24	0.0000000000
10326	57	15.6000000000	16	0.0000000000
10326	75	6.2000000000	50	0.0000000000
10327	2	15.2000000000	25	0.2000000000
10327	11	16.8000000000	50	0.2000000000
10327	30	20.7000000000	35	0.2000000000
10327	58	10.6000000000	30	0.2000000000
10328	59	44.0000000000	9	0.0000000000
10328	65	16.8000000000	40	0.0000000000
10328	68	10.0000000000	10	0.0000000000
10329	19	7.3000000000	10	0.0500000000
10329	30	20.7000000000	8	0.0500000000
10329	38	210.8000000000	20	0.0500000000
10329	56	30.4000000000	12	0.0500000000
10330	26	24.9000000000	50	0.1500000000
10330	72	27.8000000000	25	0.1500000000
10331	54	5.9000000000	15	0.0000000000
10332	18	50.0000000000	40	0.2000000000
10332	42	11.2000000000	10	0.2000000000
10332	47	7.6000000000	16	0.2000000000
10333	14	18.6000000000	10	0.0000000000
10333	21	8.0000000000	10	0.1000000000
10333	71	17.2000000000	40	0.1000000000
10334	52	5.6000000000	8	0.0000000000
10334	68	10.0000000000	10	0.0000000000
10335	2	15.2000000000	7	0.2000000000
10335	31	10.0000000000	25	0.2000000000
10335	32	25.6000000000	6	0.2000000000
10335	51	42.4000000000	48	0.2000000000
10336	4	17.6000000000	18	0.1000000000
10337	23	7.2000000000	40	0.0000000000
10337	26	24.9000000000	24	0.0000000000
10337	36	15.2000000000	20	0.0000000000
10337	37	20.8000000000	28	0.0000000000
10337	72	27.8000000000	25	0.0000000000
10338	17	31.2000000000	20	0.0000000000
10338	30	20.7000000000	15	0.0000000000
10339	4	17.6000000000	10	0.0000000000
10339	17	31.2000000000	70	0.0500000000
10339	62	39.4000000000	28	0.0000000000
10340	18	50.0000000000	20	0.0500000000
10340	41	7.7000000000	12	0.0500000000
10340	43	36.8000000000	40	0.0500000000
10341	33	2.0000000000	8	0.0000000000
10341	59	44.0000000000	9	0.1500000000
10342	2	15.2000000000	24	0.2000000000
10342	31	10.0000000000	56	0.2000000000
10342	36	15.2000000000	40	0.2000000000
10342	55	19.2000000000	40	0.2000000000
10343	64	26.6000000000	50	0.0000000000
10343	68	10.0000000000	4	0.0500000000
10343	76	14.4000000000	15	0.0000000000
10344	4	17.6000000000	35	0.0000000000
10344	8	32.0000000000	70	0.2500000000
10345	8	32.0000000000	70	0.0000000000
10345	19	7.3000000000	80	0.0000000000
10345	42	11.2000000000	9	0.0000000000
10346	17	31.2000000000	36	0.1000000000
10346	56	30.4000000000	20	0.0000000000
10347	25	11.2000000000	10	0.0000000000
10347	39	14.4000000000	50	0.1500000000
10347	40	14.7000000000	4	0.0000000000
10347	75	6.2000000000	6	0.1500000000
\.


--
-- Data for Name: Fact_Orders; Type: TABLE DATA; Schema: wh_xl_validated; Owner: -
--

COPY wh_xl_validated."Fact_Orders" ("Order_ID", "Customer_ID", "Order_Date", "Freight", "Shipper_ID", "Employee_ID") FROM stdin;
10248	VINET	2016-07-04 00:00:00	16.7500000000	3	5
10249	TOMSP	2016-07-05 00:00:00	22.2500000000	1	6
10250	HANAR	2016-07-08 00:00:00	25.0000000000	2	4
10251	VICTE	2016-07-08 00:00:00	20.2500000000	1	3
10252	SUPRD	2016-07-09 00:00:00	36.2500000000	2	4
10253	HANAR	2016-07-10 00:00:00	35.5000000000	2	3
10254	CHOPS	2016-07-11 00:00:00	24.2500000000	2	5
10255	RICSU	2016-07-12 00:00:00	37.5000000000	3	9
10256	WELLI	2016-07-15 00:00:00	16.7500000000	2	3
10257	HILAA	2016-07-16 00:00:00	21.5000000000	3	4
10258	ERNSH	2016-07-17 00:00:00	40.2500000000	1	1
10259	CENTC	2016-07-18 00:00:00	12.7500000000	3	4
10260	OTTIK	2016-07-19 00:00:00	35.5000000000	1	4
10261	QUEDE	2016-07-19 00:00:00	20.0000000000	2	4
10262	RATTC	2016-07-22 00:00:00	17.2500000000	3	8
10263	ERNSH	2016-07-23 00:00:00	56.0000000000	3	9
10264	FOLKO	2016-07-24 00:00:00	25.0000000000	3	6
10265	BLONP	2016-07-25 00:00:00	22.5000000000	1	2
10266	WARTH	2016-07-26 00:00:00	13.0000000000	3	3
10267	FRANK	2016-07-29 00:00:00	43.7500000000	1	4
10268	GROSR	2016-07-30 00:00:00	13.5000000000	3	8
10269	WHITC	2016-07-31 00:00:00	30.0000000000	1	5
10270	WARTH	2016-08-01 00:00:00	23.7500000000	1	1
10271	SPLIR	2016-08-01 00:00:00	16.0000000000	2	6
10272	RATTC	2016-08-02 00:00:00	27.5000000000	2	6
10273	QUICK	2016-08-05 00:00:00	48.0000000000	3	3
10274	VINET	2016-08-06 00:00:00	16.7500000000	1	6
10275	MAGAA	2016-08-07 00:00:00	14.5000000000	1	1
10276	TORTU	2016-08-08 00:00:00	16.2500000000	3	8
10277	MORGK	2016-08-09 00:00:00	18.0000000000	3	2
10278	BERGS	2016-08-12 00:00:00	26.0000000000	2	8
10279	LEHMS	2016-08-13 00:00:00	13.7500000000	2	8
10280	BERGS	2016-08-14 00:00:00	25.5000000000	1	2
10281	ROMEY	2016-08-14 00:00:00	12.7500000000	1	4
10282	ROMEY	2016-08-15 00:00:00	12.0000000000	1	4
10283	LILAS	2016-08-16 00:00:00	29.0000000000	3	3
10284	LEHMS	2016-08-19 00:00:00	25.2500000000	1	4
10285	QUICK	2016-08-20 00:00:00	40.2500000000	2	1
10286	QUICK	2016-08-21 00:00:00	45.0000000000	3	8
10287	RICAR	2016-08-22 00:00:00	28.7500000000	3	8
10288	REGGC	2016-08-23 00:00:00	13.2500000000	1	4
10289	BSBEV	2016-08-26 00:00:00	19.7500000000	3	7
10290	COMMI	2016-08-27 00:00:00	25.0000000000	1	8
10291	QUEDE	2016-08-27 00:00:00	21.5000000000	2	6
10292	TRADH	2016-08-28 00:00:00	15.0000000000	2	1
10293	TORTU	2016-08-29 00:00:00	18.2500000000	3	1
10294	RATTC	2016-08-30 00:00:00	28.7500000000	2	4
10295	VINET	2016-09-02 00:00:00	11.0000000000	2	2
10296	LILAS	2016-09-03 00:00:00	24.2500000000	1	6
10297	BLONP	2016-09-04 00:00:00	30.0000000000	2	5
10298	HUNGO	2016-09-05 00:00:00	41.2500000000	2	6
10299	RICAR	2016-09-06 00:00:00	18.7500000000	2	4
10300	MAGAA	2016-09-09 00:00:00	22.5000000000	2	2
10301	WANDK	2016-09-09 00:00:00	17.5000000000	2	8
10302	SUPRD	2016-09-10 00:00:00	30.0000000000	2	4
10303	GODOS	2016-09-11 00:00:00	31.2500000000	2	7
10304	TORTU	2016-09-12 00:00:00	20.5000000000	2	1
10305	OLDWO	2016-09-13 00:00:00	30.0000000000	3	8
10306	ROMEY	2016-09-16 00:00:00	16.2500000000	3	1
10307	LONEP	2016-09-17 00:00:00	13.2500000000	2	2
10308	ANATR	2016-09-18 00:00:00	11.5000000000	3	7
10309	HUNGO	2016-09-19 00:00:00	28.7500000000	1	3
10310	THEBI	2016-09-20 00:00:00	13.7500000000	2	8
10311	DUMON	2016-09-20 00:00:00	13.2500000000	3	1
10312	WANDK	2016-09-23 00:00:00	24.5000000000	2	2
10313	QUICK	2016-09-24 00:00:00	13.0000000000	2	2
10314	RATTC	2016-09-25 00:00:00	33.7500000000	2	1
10315	ISLAT	2016-09-26 00:00:00	21.0000000000	2	4
10316	RATTC	2016-09-27 00:00:00	30.0000000000	3	1
10317	LONEP	2016-09-30 00:00:00	15.0000000000	1	6
10318	ISLAT	2016-10-01 00:00:00	16.5000000000	2	8
10319	TORTU	2016-10-02 00:00:00	23.0000000000	3	7
10320	WARTH	2016-10-03 00:00:00	17.5000000000	3	5
10321	ISLAT	2016-10-03 00:00:00	12.5000000000	2	3
10322	PERIC	2016-10-04 00:00:00	15.0000000000	3	7
10323	KOENE	2016-10-07 00:00:00	13.2500000000	1	4
10324	SAVEA	2016-10-08 00:00:00	70.2500000000	1	9
10325	KOENE	2016-10-09 00:00:00	27.7500000000	3	1
10326	BOLID	2016-10-10 00:00:00	32.5000000000	2	4
10327	FOLKO	2016-10-11 00:00:00	45.0000000000	1	2
10328	FURIB	2016-10-14 00:00:00	24.7500000000	3	4
10329	SPLIR	2016-10-15 00:00:00	22.5000000000	2	4
10330	LILAS	2016-10-16 00:00:00	28.7500000000	1	3
10331	BONAP	2016-10-16 00:00:00	13.7500000000	1	9
10332	MEREP	2016-10-17 00:00:00	26.5000000000	2	3
10333	WARTH	2016-10-18 00:00:00	25.0000000000	3	5
10334	VICTE	2016-10-21 00:00:00	14.5000000000	2	8
10335	HUNGO	2016-10-22 00:00:00	31.5000000000	2	7
10336	PRINI	2016-10-23 00:00:00	14.5000000000	2	7
10337	FRANK	2016-10-24 00:00:00	44.2500000000	3	4
10338	OLDWO	2016-10-25 00:00:00	18.7500000000	3	4
10339	MEREP	2016-10-28 00:00:00	37.0000000000	2	2
10340	BONAP	2016-10-29 00:00:00	28.0000000000	3	1
10341	SIMOB	2016-10-29 00:00:00	14.2500000000	3	7
10342	FRANK	2016-10-30 00:00:00	50.0000000000	2	4
10343	LEHMS	2016-10-31 00:00:00	27.2500000000	1	4
10344	WHITC	2016-11-01 00:00:00	36.2500000000	2	4
10345	QUICK	2016-11-04 00:00:00	49.7500000000	2	2
10346	RATTC	2016-11-05 00:00:00	24.0000000000	3	3
10347	FAMIA	2016-11-06 00:00:00	27.5000000000	3	4
\.


--
-- Name: Dim_VenueHouse Dim_VenueHouse_pkey; Type: CONSTRAINT; Schema: dx_stage_9b130d0308c2404193242dce0d90c3de; Owner: -
--

ALTER TABLE ONLY dx_stage_9b130d0308c2404193242dce0d90c3de."Dim_VenueHouse"
    ADD CONSTRAINT "Dim_VenueHouse_pkey" PRIMARY KEY ("House_Code");


--
-- Name: Dim_VenueHouse Dim_VenueHouse_pkey; Type: CONSTRAINT; Schema: dx_stage_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

ALTER TABLE ONLY dx_stage_b82484015ae64d7196e413cbe7e1c2b8."Dim_VenueHouse"
    ADD CONSTRAINT "Dim_VenueHouse_pkey" PRIMARY KEY ("House_Code");


--
-- Name: daxora_warehouse_publications_v1 daxora_warehouse_publications_v1_pkey; Type: CONSTRAINT; Schema: wh_admission_live; Owner: -
--

ALTER TABLE ONLY wh_admission_live.daxora_warehouse_publications_v1
    ADD CONSTRAINT daxora_warehouse_publications_v1_pkey PRIMARY KEY (publication_id);


--
-- Name: Dim_TariffVersion Dim_TariffVersion_pkey; Type: CONSTRAINT; Schema: wh_contract_catalog; Owner: -
--

ALTER TABLE ONLY wh_contract_catalog."Dim_TariffVersion"
    ADD CONSTRAINT "Dim_TariffVersion_pkey" PRIMARY KEY ("Territory", "Fiscal_Year", "Band", "Revision");


--
-- Name: daxora_warehouse_publications_v1 daxora_warehouse_publications_v1_pkey; Type: CONSTRAINT; Schema: wh_contract_catalog; Owner: -
--

ALTER TABLE ONLY wh_contract_catalog.daxora_warehouse_publications_v1
    ADD CONSTRAINT daxora_warehouse_publications_v1_pkey PRIMARY KEY (publication_id);


--
-- Name: Dim_Adjuster Dim_Adjuster_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Adjuster"
    ADD CONSTRAINT "Dim_Adjuster_pkey" PRIMARY KEY ("Adjuster_Code");


--
-- Name: Dim_Asset Dim_Asset_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Asset"
    ADD CONSTRAINT "Dim_Asset_pkey" PRIMARY KEY ("Asset_Code");


--
-- Name: Dim_BookingChannel Dim_BookingChannel_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_BookingChannel"
    ADD CONSTRAINT "Dim_BookingChannel_pkey" PRIMARY KEY ("Booking_Channel_Code");


--
-- Name: Dim_Campus Dim_Campus_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Campus"
    ADD CONSTRAINT "Dim_Campus_pkey" PRIMARY KEY ("Campus_Code");


--
-- Name: Dim_Carrier Dim_Carrier_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Carrier"
    ADD CONSTRAINT "Dim_Carrier_pkey" PRIMARY KEY ("Carrier_Code");


--
-- Name: Dim_Commodity Dim_Commodity_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Commodity"
    ADD CONSTRAINT "Dim_Commodity_pkey" PRIMARY KEY ("Commodity_Code");


--
-- Name: Dim_Course Dim_Course_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Course"
    ADD CONSTRAINT "Dim_Course_pkey" PRIMARY KEY ("Course_Code");


--
-- Name: Dim_Department Dim_Department_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Department"
    ADD CONSTRAINT "Dim_Department_pkey" PRIMARY KEY ("Department_Code");


--
-- Name: Dim_Depot Dim_Depot_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Depot"
    ADD CONSTRAINT "Dim_Depot_pkey" PRIMARY KEY ("Depot_Code");


--
-- Name: Dim_Employee Dim_Employee_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Employee"
    ADD CONSTRAINT "Dim_Employee_pkey" PRIMARY KEY ("Employee_Code");


--
-- Name: Dim_Grade Dim_Grade_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Grade"
    ADD CONSTRAINT "Dim_Grade_pkey" PRIMARY KEY ("Grade_Code");


--
-- Name: Dim_Hotel Dim_Hotel_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Hotel"
    ADD CONSTRAINT "Dim_Hotel_pkey" PRIMARY KEY ("Hotel_Code");


--
-- Name: Dim_Network Dim_Network_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Network"
    ADD CONSTRAINT "Dim_Network_pkey" PRIMARY KEY ("Network_Code");


--
-- Name: Dim_Peril Dim_Peril_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Peril"
    ADD CONSTRAINT "Dim_Peril_pkey" PRIMARY KEY ("Peril_Code");


--
-- Name: Dim_Policy Dim_Policy_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Policy"
    ADD CONSTRAINT "Dim_Policy_pkey" PRIMARY KEY ("Policy_Code");


--
-- Name: Dim_RoomClass Dim_RoomClass_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_RoomClass"
    ADD CONSTRAINT "Dim_RoomClass_pkey" PRIMARY KEY ("Room_Class_Code");


--
-- Name: Dim_Route Dim_Route_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Route"
    ADD CONSTRAINT "Dim_Route_pkey" PRIMARY KEY ("Route_Code");


--
-- Name: Dim_Student Dim_Student_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Student"
    ADD CONSTRAINT "Dim_Student_pkey" PRIMARY KEY ("Student_Code");


--
-- Name: Dim_Subscriber Dim_Subscriber_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Subscriber"
    ADD CONSTRAINT "Dim_Subscriber_pkey" PRIMARY KEY ("Subscriber_Code");


--
-- Name: Dim_Supplier Dim_Supplier_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Supplier"
    ADD CONSTRAINT "Dim_Supplier_pkey" PRIMARY KEY ("Supplier_Code");


--
-- Name: Dim_Tariff Dim_Tariff_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Tariff"
    ADD CONSTRAINT "Dim_Tariff_pkey" PRIMARY KEY ("Tariff_Code");


--
-- Name: Dim_Technician Dim_Technician_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Technician"
    ADD CONSTRAINT "Dim_Technician_pkey" PRIMARY KEY ("Technician_Code");


--
-- Name: Dim_Warehouse Dim_Warehouse_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Warehouse"
    ADD CONSTRAINT "Dim_Warehouse_pkey" PRIMARY KEY ("Warehouse_Code");


--
-- Name: Dim_Workshop Dim_Workshop_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32."Dim_Workshop"
    ADD CONSTRAINT "Dim_Workshop_pkey" PRIMARY KEY ("Workshop_Code");


--
-- Name: daxora_warehouse_publications_v1 daxora_warehouse_publications_v1_pkey; Type: CONSTRAINT; Schema: wh_domains32; Owner: -
--

ALTER TABLE ONLY wh_domains32.daxora_warehouse_publications_v1
    ADD CONSTRAINT daxora_warehouse_publications_v1_pkey PRIMARY KEY (publication_id);


--
-- Name: Dim_Customers Dim_Customers_pkey; Type: CONSTRAINT; Schema: wh_nw_aggregates; Owner: -
--

ALTER TABLE ONLY wh_nw_aggregates."Dim_Customers"
    ADD CONSTRAINT "Dim_Customers_pkey" PRIMARY KEY ("Customer_ID");


--
-- Name: Dim_ProductCategories Dim_ProductCategories_pkey; Type: CONSTRAINT; Schema: wh_nw_aggregates; Owner: -
--

ALTER TABLE ONLY wh_nw_aggregates."Dim_ProductCategories"
    ADD CONSTRAINT "Dim_ProductCategories_pkey" PRIMARY KEY ("Category_ID");


--
-- Name: Dim_Products Dim_Products_pkey; Type: CONSTRAINT; Schema: wh_nw_aggregates; Owner: -
--

ALTER TABLE ONLY wh_nw_aggregates."Dim_Products"
    ADD CONSTRAINT "Dim_Products_pkey" PRIMARY KEY ("Product_ID");


--
-- Name: daxora_warehouse_publications_v1 daxora_warehouse_publications_v1_pkey; Type: CONSTRAINT; Schema: wh_nw_aggregates; Owner: -
--

ALTER TABLE ONLY wh_nw_aggregates.daxora_warehouse_publications_v1
    ADD CONSTRAINT daxora_warehouse_publications_v1_pkey PRIMARY KEY (publication_id);


--
-- Name: Dim_Customers Dim_Customers_pkey; Type: CONSTRAINT; Schema: wh_nw_validated; Owner: -
--

ALTER TABLE ONLY wh_nw_validated."Dim_Customers"
    ADD CONSTRAINT "Dim_Customers_pkey" PRIMARY KEY ("Customer_ID");


--
-- Name: Dim_ProductCategories Dim_ProductCategories_pkey; Type: CONSTRAINT; Schema: wh_nw_validated; Owner: -
--

ALTER TABLE ONLY wh_nw_validated."Dim_ProductCategories"
    ADD CONSTRAINT "Dim_ProductCategories_pkey" PRIMARY KEY ("Category_ID");


--
-- Name: Dim_Products Dim_Products_pkey; Type: CONSTRAINT; Schema: wh_nw_validated; Owner: -
--

ALTER TABLE ONLY wh_nw_validated."Dim_Products"
    ADD CONSTRAINT "Dim_Products_pkey" PRIMARY KEY ("Product_ID");


--
-- Name: Fact_PaymentEvents Fact_PaymentEvents_pkey; Type: CONSTRAINT; Schema: wh_payments; Owner: -
--

ALTER TABLE ONLY wh_payments."Fact_PaymentEvents"
    ADD CONSTRAINT "Fact_PaymentEvents_pkey" PRIMARY KEY ("Event_ID");


--
-- Name: Bridge_EmployeeTerritoryAssignments Bridge_EmployeeTerritoryAssignments_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Bridge_EmployeeTerritoryAssignments"
    ADD CONSTRAINT "Bridge_EmployeeTerritoryAssignments_pkey" PRIMARY KEY ("Employee_ID", "Territory_ID");


--
-- Name: Dim_Categories Dim_Categories_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Dim_Categories"
    ADD CONSTRAINT "Dim_Categories_pkey" PRIMARY KEY ("Category_ID");


--
-- Name: Dim_Customers Dim_Customers_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Dim_Customers"
    ADD CONSTRAINT "Dim_Customers_pkey" PRIMARY KEY ("Customer_ID");


--
-- Name: Dim_Employees Dim_Employees_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Dim_Employees"
    ADD CONSTRAINT "Dim_Employees_pkey" PRIMARY KEY ("Employee_ID");


--
-- Name: Dim_Products Dim_Products_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Dim_Products"
    ADD CONSTRAINT "Dim_Products_pkey" PRIMARY KEY ("Product_ID");


--
-- Name: Dim_Regions Dim_Regions_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Dim_Regions"
    ADD CONSTRAINT "Dim_Regions_pkey" PRIMARY KEY ("Region_ID");


--
-- Name: Dim_Shippers Dim_Shippers_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Dim_Shippers"
    ADD CONSTRAINT "Dim_Shippers_pkey" PRIMARY KEY ("Shipper_ID");


--
-- Name: Dim_Suppliers Dim_Suppliers_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Dim_Suppliers"
    ADD CONSTRAINT "Dim_Suppliers_pkey" PRIMARY KEY ("Supplier_ID");


--
-- Name: Dim_Territories Dim_Territories_pkey; Type: CONSTRAINT; Schema: wh_xl_validated; Owner: -
--

ALTER TABLE ONLY wh_xl_validated."Dim_Territories"
    ADD CONSTRAINT "Dim_Territories_pkey" PRIMARY KEY ("Territory_ID");


--
-- Name: Dim_VenueHouse; Type: MATERIALIZED VIEW DATA; Schema: dx_release_9b130d0308c2404193242dce0d90c3de; Owner: -
--

REFRESH MATERIALIZED VIEW dx_release_9b130d0308c2404193242dce0d90c3de."Dim_VenueHouse";


--
-- Name: Fact_TicketAdmission; Type: MATERIALIZED VIEW DATA; Schema: dx_release_9b130d0308c2404193242dce0d90c3de; Owner: -
--

REFRESH MATERIALIZED VIEW dx_release_9b130d0308c2404193242dce0d90c3de."Fact_TicketAdmission";


--
-- Name: Fact_WeatherProbeReading; Type: MATERIALIZED VIEW DATA; Schema: dx_release_9b130d0308c2404193242dce0d90c3de; Owner: -
--

REFRESH MATERIALIZED VIEW dx_release_9b130d0308c2404193242dce0d90c3de."Fact_WeatherProbeReading";


--
-- Name: Dim_VenueHouse; Type: MATERIALIZED VIEW DATA; Schema: dx_release_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

REFRESH MATERIALIZED VIEW dx_release_b82484015ae64d7196e413cbe7e1c2b8."Dim_VenueHouse";


--
-- Name: Fact_TicketAdmission; Type: MATERIALIZED VIEW DATA; Schema: dx_release_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

REFRESH MATERIALIZED VIEW dx_release_b82484015ae64d7196e413cbe7e1c2b8."Fact_TicketAdmission";


--
-- Name: Fact_WeatherProbeReading; Type: MATERIALIZED VIEW DATA; Schema: dx_release_b82484015ae64d7196e413cbe7e1c2b8; Owner: -
--

REFRESH MATERIALIZED VIEW dx_release_b82484015ae64d7196e413cbe7e1c2b8."Fact_WeatherProbeReading";


--
-- PostgreSQL database dump complete
--

\unrestrict IGJdpsnLvAx9G63PQFoFg6lzDNHef9xuHgkoSc59IYEJsAGlGWzds5tQeq5xuCy


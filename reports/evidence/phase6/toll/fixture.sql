BEGIN;
CREATE TABLE public.toll_plazas(station_tag text PRIMARY KEY,municipality text NOT NULL);
CREATE TABLE public.toll_fleets(fleet_token integer PRIMARY KEY,company text NOT NULL);
CREATE TABLE public.toll_passages(passage_no bigint PRIMARY KEY,gate_ref text NOT NULL,operator_ref integer NOT NULL,occurred_at timestamp NOT NULL,fee_aed numeric(14,2) NOT NULL);
INSERT INTO public.toll_plazas SELECT 'Z-'||i,'Town '||i FROM generate_series(1,8)i;
INSERT INTO public.toll_fleets SELECT 500+i,'Fleet '||i FROM generate_series(1,15)i;
INSERT INTO public.toll_passages SELECT 10000+i,'Z-'||(1+i%8),501+i%15,timestamp '2025-03-03'+i*interval '5 minutes',i*0.25 FROM generate_series(1,120)i;
COMMIT;
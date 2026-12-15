CREATE TABLE public.holdout_venue (house_code text primary key, auditorium text not null);
CREATE TABLE public.holdout_admission (ticket_no bigint primary key, site text references public.holdout_venue(house_code), show_date date not null, paid numeric(9,2) not null, currency_code char(3) not null);
COMMENT ON COLUMN public.holdout_admission.paid IS 'Signed ticket settlement amount, denominated in currency_code. Refunds are negative.';
CREATE TABLE public.holdout_probe (reading_id bigint primary key, taken_on date not null, humidity_pct numeric(5,2) not null);
COMMENT ON TABLE public.holdout_probe IS 'Independent weather station humidity observations; one observation per reading identifier.';
INSERT INTO public.holdout_venue VALUES ('E','East Hall'),('W','West Hall');
INSERT INTO public.holdout_admission VALUES (101,'E','2026-04-10',25,'USD'),(102,'E','2026-04-10',25,'USD'),(103,'E','2026-04-11',-10,'USD'),(104,'W','2026-04-10',30,'EUR');
INSERT INTO public.holdout_probe VALUES (101,'2026-04-10',52.00),(102,'2026-04-10',53.50),(103,'2026-04-11',51.25),(104,'2026-04-12',65.25);

-- Use a new, empty care_supplies database in an isolated PostgreSQL instance.
create table suppliers(supplier_key integer primary key, trading_name text not null);
create table clinics(clinic_key integer primary key, clinic_name text not null);
create table deliveries(delivery_key integer primary key, receiving_office integer not null references clinics(clinic_key), fulfilled_by integer not null, received_on date not null, net_cost_aed numeric(14,2) not null, vat_pct numeric(5,2) not null, revision bigint unique not null);
create table alerts(alert_code text, alert_label text);
insert into suppliers values(105,'  Atlas Trade  '),(106,'Blue Bay'),(107,'Gulf Supply'),(108,'Southern Freight');
insert into clinics values (31,'City Clinic'),(32,'Hill Clinic'),(33,'West Clinic'),(34,'River Clinic');
insert into deliveries values(21,31,106,'2026-09-10',15.10,5,5101),(22,31,106,'2026-09-11',15.10,5,5102),(23,33,105,'2026-10-10',142.22,0,5103),(24,32,107,'2026-10-11',-3.64,5,5104),(25,34,108,'2026-10-12',220.22,5,5105),(26,34,106,'2026-10-13',50.00,5,5106),(27,33,108,'2026-10-14',30.01,5,5107),(28,32,105,'2026-10-15',9.99,5,5108);
insert into alerts values('K','Keep cool'),('K','Keep cool'),('P','Priority');
comment on column deliveries.fulfilled_by is 'Registered supplier that completed this delivery';
comment on column deliveries.revision is 'Globally increasing commit sequence on all inserts and updates';
comment on column deliveries.net_cost_aed is 'Signed cost after credit adjustments for one delivery in AED';

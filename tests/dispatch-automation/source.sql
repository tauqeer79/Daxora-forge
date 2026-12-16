create table depots(depot_id int primary key, depot_label text not null, storage_capacity text not null, opened_date text not null);
create table carriers(carrier_key int primary key, brand_name text not null);
create table shipments(shipment_id int primary key, depot_id int not null references depots, handled_by int not null, shipped_on date not null, freight_amount_aed decimal(14,2) not null, discount_pct decimal(6,2) not null, revision bigint unique not null);
create table handling_notes(note_code text not null,body text not null);
insert into depots values(81,'  Upper Yard  ','150','2020-05-01'),(82,'Riverside Hub','275','2020-05-01'),(83,'  Green Dock','150','2021-04-01'),(84,'Ocean Yard','200','2021-04-01');
insert into carriers values (501,'North Express'),(502,'Arrow Transport'),(503,'Pacific Transit'),(504,'Air Cargo');
insert into shipments values
(1,81,501,'2026-07-02',26.45,5,1001),(2,81,501,'2026-07-02',26.45,5,1002),
(3,82,502,'2026-07-18',32.10,10,1003),(4,83,503,'2026-07-22',65,5,1004),
(5,83,504,'2026-08-01',91.29,2,1005),(6,81,501,'2026-08-13',46.61,0,1006),
(7,84,502,'2026-08-17',27.10,0,1007),(8,84,504,'2026-08-19',35,10,1008);
insert into handling_notes values ('R','Keep dry'),('R','Keep dry'),('S','Load last');
comment on column shipments.handled_by is 'Responsible carrier key';
comment on column shipments.revision is 'Strictly increasing commit sequence allocated on insert and update. Hard deletes do not emit a new revision.';
comment on column depots.storage_capacity is 'Number of pallet positions stored as plain integer text.';
comment on column shipments.freight_amount_aed is 'Freight charge in AED at shipment grain; additive within currency.';

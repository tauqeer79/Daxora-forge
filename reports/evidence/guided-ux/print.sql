create table studios(studio_id int primary key,studio_name text not null);
create table invoices(invoice_id int primary key,studio_id int not null references studios,invoice_date date not null,amount_aed numeric(12,2) not null);
insert into studios values (1,'Copper Press'),(2,'Sky Press');
insert into invoices values(11,1,'2026-11-01',32.10),(12,1,'2026-11-02',32.10),(13,2,'2026-11-02',51.25);

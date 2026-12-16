create table suppliers(supplier_id int primary key,supplier_name text not null);
create table depots(depot_id int primary key,depot_name text not null);
create table products(product_id int primary key,product_name text not null);
create table receipts(receipt_id int primary key,supplier_id int not null references suppliers,depot_id int not null references depots,product_id int not null references products,received_on date not null,quantity int not null,cost_aed decimal(14,2) not null);
insert into suppliers values(1,'Pine Logistics'),(2,'Ocean Freight');
insert into depots values(10,'Central Depot'),(20,'West Depot');
insert into products values(101,'Blue paper'),(102,'Green tape');
insert into receipts values (1,1,10,101,'2026-10-30',5,12.50),(2,1,20,102,'2026-11-01',8,18.35),(3,2,10,101,'2026-11-02',5,12.50),(4,2,20,102,'2026-11-03',4,30.25);

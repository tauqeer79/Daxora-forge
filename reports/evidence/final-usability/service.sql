create table workshops (shop_no integer primary key, branch_label text not null);
create table mechanics (worker_key integer primary key, display_name text not null);
create table service_types (task_code integer primary key, task_name text not null);
create table repair_charges (
 entry_no int primary key, shop_no integer not null references workshops,
 performed_by integer not null, task_code integer not null references service_types,
 charged_on date not null, charge_aed decimal(14,2) not null,
 labor_mins text not null, change_seq bigint not null unique
);
insert into workshops values(41,'  East Repair  '),(42,'West Repair'),(43,'North Repair');
insert into mechanics values(601,'Amal Noor'),(602,'Alex Rahim'),(603,'Samir Omar'),(604,'Maya Ali');
insert into service_types values(901,'Inspection'),(902,' Belt fitting '),(903,'Calibration');
insert into repair_charges values
(101,41,601,901,'2026-10-02',35.25,'40',1001),
(102,41,601,901,'2026-10-02',35.25,'40',1002),
(103,42,602,902,'2026-10-10',80.50,'60',1003),
(104,43,603,901,'2026-10-17',55.00,'45',1004),
(105,42,604,903,'2026-11-01',71.35,'50',1005),
(106,41,602,901,'2026-11-03',18.85,'15',1006),
(107,42,603,902,'2026-11-08',80.50,'60',1007),
(108,43,604,903,'2026-11-15',65.30,'55',1008);
comment on column repair_charges.change_seq is 'Application assigns the next strictly increasing sequence on every insert and update. Deletes are tracked separately.';
comment on column repair_charges.labor_mins is 'Duration in whole minutes exported as text.';
comment on column repair_charges.performed_by is 'Worker responsible for the repair.';
create table inspection_notes (note_ref text not null, note_body text not null);
insert into inspection_notes values ('X-1','Check pressure'),('X-1','Check pressure'),('X-2','Test drive');

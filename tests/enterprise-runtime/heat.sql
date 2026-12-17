-- Fresh private sources. Load once in a disposable database.
create schema heat;
create table heat.properties(property_no int primary key,complex_label text not null);
create table heat.statements(statement_id int primary key,served_at int not null, issued_on date not null,total_aed numeric(12,2) not null,revision int unique not null);
create table heat.charges(statement_ref int references heat.statements(statement_id),line_no int,units int not null,amount_aed numeric(12,2) not null,primary key(statement_ref,line_no));
create table heat.meter_readings(site_code int references heat.properties(property_no),read_on date,cumulative_kwh numeric(15,3),primary key(site_code,read_on));
create table heat.notes(memo text, tag text);
insert into heat.properties values (701,'  Ivy House  '),(709,'Wren Yard'),(714,'Ash View'),(738,'Jade Mill');
insert into heat.statements values(811,701,'2025-09-15',32.20,1),(863,709,'2025-10-02',49.55,2),(883,714,'2025-10-09',-4.05,3),(892,738,'2025-10-11',40.10,4),(897,709,'2025-11-03',20.00,5),(902,701,'2025-11-12',51.00,6);
insert into heat.charges values(811,1,1,16.10),(811,2,1,16.10),(863,1,6,49.55),(883,1,-1,-4.05),(892,1,4,40.10),(897,1,1,20),(902,1,1,30),(902,2,2,21);
insert into heat.meter_readings values(701,'2025-10-31',340.25),(701,'2025-11-30',358.30),(709,'2025-10-31',26.85),(709,'2025-11-30',34.27),(714,'2025-11-30',95.125),(738,'2025-11-30',75.592);
insert into heat.notes values ('Manual check','12'),('Manual check','12'),('  seasonal  ','n/a');


CREATE TABLE dbo.airframes(fleet varchar(8),tail int,display_label nvarchar(60) not null,primary key(fleet,tail));
CREATE TABLE dbo.hangars(bay_id int primary key,facility_name nvarchar(50) not null);
CREATE TABLE dbo.servicing(visit_key int primary key,company varchar(8),unit int,bay int not null,completed_on date,labor_aed decimal(14,2),edit_no bigint unique,foreign key(company,unit) references dbo.airframes(fleet,tail));
INSERT dbo.airframes values('A',10,'  Coastal  '),('A',12,'Hills'),('B',10,'Plateau'),('B',12,'Dunes');
INSERT dbo.hangars values(501,'West'),(503,'East'),(509,'North');
INSERT dbo.servicing values (910,'A',10,501,'20251001',85.50,41),(911,'B',10,501,'20251002',12.25,42),(914,'A',12,503,'20251002',12.25,43),(918,'B',12,509,'20251015',16.10,44),(924,'A',10,503,'20251020',-5.00,45);

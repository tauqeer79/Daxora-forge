BEGIN;
CREATE SCHEMA sailqa;
CREATE TABLE sailqa.marinas (berth_zone int primary key, harbour_name text not null);
CREATE TABLE sailqa.moorings (receipt_no int primary key, zone_ref int not null references sailqa.marinas, arrival date not null, fee_aed numeric(14,2) not null);
INSERT INTO sailqa.marinas VALUES (51,'   Bay East '),(52,'North Basin');
INSERT INTO sailqa.moorings VALUES (301,51,'2026-01-21',20.50),(302,52,'2026-01-21',18.25),(303,51,'2026-01-22',20.50),(304,52,'2026-01-23',-1.25);
COMMIT;

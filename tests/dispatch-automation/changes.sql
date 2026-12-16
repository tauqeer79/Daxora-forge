-- Apply once to an isolated copy of source.sql after the first verified publication.
begin;
insert into shipments values(9,82,502,'2026-06-01',19.19,0,1009),(10,84,504,'2026-09-10',25.00,0,1010);
update shipments set freight_amount_aed=40.10, revision=1011 where shipment_id=3;
delete from shipments where shipment_id=5;
commit;

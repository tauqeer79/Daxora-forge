-- Fixture only. Source schema in the isolated PostgreSQL test database.
BEGIN;
CREATE SCHEMA exhibitqa;
CREATE TABLE exhibitqa.gallery (gallery_id int PRIMARY KEY, gallery_name text NOT NULL);
INSERT INTO exhibitqa.gallery VALUES (1,'  East Hall '),(2,'North Wing'),(3,'West Gallery');
CREATE TABLE exhibitqa.admission (
  ticket_id int PRIMARY KEY, gallery_id int REFERENCES exhibitqa.gallery, amount_aed numeric(12,2)
);
INSERT INTO exhibitqa.admission VALUES (101,1,20.25),(102,1,12.50),(103,2,13),(104,3,5.25);
COMMIT;

-- Run once against a new, isolated MySQL-compatible server. The fixture deliberately inserts two orphan records.
CREATE DATABASE daxora_catalog_fixture;
USE daxora_catalog_fixture;
CREATE TABLE parent (
  district INT NOT NULL, sequence_no INT NOT NULL,
  caption VARCHAR(40) COMMENT 'Display title', price DECIMAL(11,3),
  PRIMARY KEY(sequence_no,district), UNIQUE KEY ux_caption(caption)
) COMMENT='District register';
CREATE TABLE child (
  entry_id INT PRIMARY KEY, territory INT, serial INT,
  CONSTRAINT fk_pair FOREIGN KEY(serial,territory) REFERENCES parent(sequence_no,district)
);
INSERT INTO parent VALUES(3,1,'a',10.555),(3,2,'b',9.000);
INSERT INTO child VALUES(1,3,1),(2,3,1),(3,3,2),(4,NULL,1);
SET FOREIGN_KEY_CHECKS=0;
INSERT INTO child VALUES(5,8,9),(6,8,9);
SET FOREIGN_KEY_CHECKS=1;

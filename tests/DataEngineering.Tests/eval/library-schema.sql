SET QUOTED_IDENTIFIER ON;
CREATE TABLE dbo.Parent (
    Region int NOT NULL, LocalId int NOT NULL, ExternalRef varchar(20) NOT NULL UNIQUE,
    PRIMARY KEY (Region, LocalId)
);
CREATE TABLE dbo.Child (
    R int NOT NULL, L int NOT NULL, Tag varchar(20),
    CONSTRAINT fk_pair FOREIGN KEY(R,L) REFERENCES dbo.Parent(Region,LocalId)
);
CREATE INDEX ix_child ON dbo.Child(L) INCLUDE(Tag) WHERE Tag IS NOT NULL;
INSERT INTO dbo.Parent VALUES (10,20,'X'),(10,21,'Y'),(11,20,'Z');
INSERT INTO dbo.Child VALUES (10,20,'first'),(10,20,'second'),(11,20,NULL);

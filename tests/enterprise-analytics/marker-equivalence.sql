BEGIN;
CREATE TEMP TABLE dx_keys(k0 bigint NOT NULL, v bigint NOT NULL, PRIMARY KEY(k0)) ON COMMIT DROP;
CREATE TEMP TABLE prior(k bigint PRIMARY KEY, v bigint) ON COMMIT DROP;
INSERT INTO prior VALUES (1,10),(2,20),(3,30);
CREATE TEMP VIEW checks AS SELECT
 EXISTS(SELECT 1 FROM dx_keys s LEFT JOIN prior p ON p.k=s.k0 WHERE s.v<=30 AND p.v IS DISTINCT FROM s.v) AS original,
 (SELECT count(*)>0 FROM dx_keys s LEFT JOIN prior p ON p.k=s.k0 WHERE s.v<=30 AND p.v IS DISTINCT FROM s.v) AS revised;
INSERT INTO dx_keys VALUES (1,10),(2,20),(3,30);
SELECT 'quiet',*,false AS expected FROM checks;
INSERT INTO dx_keys VALUES(4,31);
SELECT 'newer',*,false FROM checks;
UPDATE dx_keys SET v=28 WHERE k0=4;
SELECT 'late',*,true FROM checks;
DELETE FROM dx_keys WHERE k0=4 OR k0=2;
SELECT 'delete',*,false FROM checks;
UPDATE dx_keys SET v=3 WHERE k0=3;
SELECT 'historical correction',*,true FROM checks;
ROLLBACK;

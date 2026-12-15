CREATE TABLE dbo.holdout_policy (contract_id varchar(10) primary key, region_code varchar(8) not null);
CREATE TABLE dbo.holdout_reserve_history (contract_ref varchar(10) not null references dbo.holdout_policy(contract_id), valuation_date date not null, reserve_usd decimal(12,2) not null, primary key(contract_ref,valuation_date));
INSERT INTO dbo.holdout_policy VALUES ('A1','EAST'),('B2','WEST');
INSERT INTO dbo.holdout_reserve_history VALUES ('A1','2026-02-28',100.25),('A1','2026-03-31',87.50),('B2','2026-02-28',0),('B2','2026-03-31',65.75);
EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'End-of-day outstanding claim reserve in US dollars. A stock balance at valuation date, additive across contracts on the same date only.', @level0type=N'SCHEMA',@level0name=N'dbo',@level1type=N'TABLE',@level1name=N'holdout_reserve_history',@level2type=N'COLUMN',@level2name=N'reserve_usd';

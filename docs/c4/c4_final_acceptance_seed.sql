-- C4 final acceptance run (runbook 08 Dec 2026, Step 0.3): two fresh synthetic
-- tenants, isolated from the retained c4-walkthrough evidence tenant.
--   c4-final    : the acceptance shop (owner / manager / cashier)
--   c4-final-b  : second tenant, used only for cross-tenant probes (Step 7)
-- Additive only. Does not touch any existing tenant. Run against boutiquepos_c1.
-- Password hash and PIN hash are the same ones used by c4_walkthrough_seed.sql:
--   password for every user: Walkthrough!2026
--   PIN (owner and manager):  1234

INSERT INTO "Tenants" ("Id", "Name", "Slug", "IsActive", "CreatedAt") VALUES
  ('4306a33c-2a86-44ae-87cf-30b4ca911063', 'C4 Final Acceptance Shop',   'c4-final',   true, now()),
  ('9ee6150c-4aa9-49f7-a23a-048b5a82e02e', 'C4 Final Acceptance Shop B', 'c4-final-b', true, now());

INSERT INTO "Users" ("Id", "TenantId", "Email", "PasswordHash", "PinHash", "PinSetAt", "FullName", "Role", "IsActive", "FailedLoginCount", "CreatedAt") VALUES
  ('0662d2e5-110f-4372-8008-364737d4d068', '4306a33c-2a86-44ae-87cf-30b4ca911063', 'owner@c4final.test',     '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', '$2b$12$fi6BVqmn2YVESDbrbG.uc.GqEokDP1Dg/IO/iGy78DsAIynYvON5O', now(), 'Final Owner',   1, true, 0, now()),
  ('b2fe159c-1429-445e-b2c6-4066d08ee72a', '4306a33c-2a86-44ae-87cf-30b4ca911063', 'manager@c4final.test',   '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', '$2b$12$fi6BVqmn2YVESDbrbG.uc.GqEokDP1Dg/IO/iGy78DsAIynYvON5O', now(), 'Final Manager', 2, true, 0, now()),
  ('44d06d33-ec10-4366-9ca9-9f05a517dc33', '4306a33c-2a86-44ae-87cf-30b4ca911063', 'cashier@c4final.test',   '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', NULL, NULL, 'Final Cashier', 3, true, 0, now()),
  ('45c44247-ac65-4217-ba23-9d16e8308d64', '9ee6150c-4aa9-49f7-a23a-048b5a82e02e', 'owner@c4finalb.test',    '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', '$2b$12$fi6BVqmn2YVESDbrbG.uc.GqEokDP1Dg/IO/iGy78DsAIynYvON5O', now(), 'Final B Owner',   1, true, 0, now()),
  ('689ac634-a7db-4df8-8e71-0940ac150465', '9ee6150c-4aa9-49f7-a23a-048b5a82e02e', 'manager@c4finalb.test',  '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', '$2b$12$fi6BVqmn2YVESDbrbG.uc.GqEokDP1Dg/IO/iGy78DsAIynYvON5O', now(), 'Final B Manager', 2, true, 0, now()),
  ('c4ae5601-5ad9-421d-8c08-69684ffae25a', '9ee6150c-4aa9-49f7-a23a-048b5a82e02e', 'cashier@c4finalb.test',  '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', NULL, NULL, 'Final B Cashier', 3, true, 0, now());

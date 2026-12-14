-- C4 UI walkthrough: one throwaway tenant + 3 users, for the manual
-- screen -> API -> DB -> report walkthrough. Safe to delete afterward
-- (see c4_walkthrough_cleanup.sql in the same folder).
-- Run against boutiquepos_c1 only.

INSERT INTO "Tenants" ("Id", "Name", "Slug", "IsActive", "CreatedAt")
VALUES ('bce8e81c-ca7c-46b1-b145-6434437e5c42', 'C4 Walkthrough Shop', 'c4-walkthrough', true, now());

INSERT INTO "Users" ("Id", "TenantId", "Email", "PasswordHash", "PinHash", "PinSetAt", "FullName", "Role", "IsActive", "FailedLoginCount", "CreatedAt")
VALUES
  ('919918b0-cea5-4866-a099-8dfb0385f1ca', 'bce8e81c-ca7c-46b1-b145-6434437e5c42', 'owner@c4walkthrough.test',   '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', NULL, NULL, 'Walkthrough Owner',   1, true, 0, now()),
  ('8b880a1b-d81f-4959-a9c0-baa9d413eead', 'bce8e81c-ca7c-46b1-b145-6434437e5c42', 'manager@c4walkthrough.test', '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', '$2b$12$fi6BVqmn2YVESDbrbG.uc.GqEokDP1Dg/IO/iGy78DsAIynYvON5O', now(), 'Walkthrough Manager', 2, true, 0, now()),
  ('428de6cc-2c4a-49fe-b086-0337dfceafa6', 'bce8e81c-ca7c-46b1-b145-6434437e5c42', 'cashier@c4walkthrough.test', '$2b$12$jTMmzwo9HZ61WwnFLXm.6uLQIZyMSFtAMBmcXas19LhLB9pubybAG', NULL, NULL, 'Walkthrough Cashier', 3, true, 0, now());

-- Login password for all three: Walkthrough!2026
-- Manager PIN (for approvals): 1234

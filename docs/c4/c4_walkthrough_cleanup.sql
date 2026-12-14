-- Removes the throwaway C4 walkthrough tenant and its users/data.
-- Run after the walkthrough is done and evidence is captured.
DELETE FROM "Users" WHERE "TenantId" = 'bce8e81c-ca7c-46b1-b145-6434437e5c42';
DELETE FROM "Tenants" WHERE "Id" = 'bce8e81c-ca7c-46b1-b145-6434437e5c42';

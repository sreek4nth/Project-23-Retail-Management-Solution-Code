// W1 slice 8b: matches /api/organization/support-access.
export interface SupportAccount {
  userId: string;
  fullName: string;
  email: string;
  role: string;
  isActive: boolean;
  isSupportAccount: boolean;
  openUntil: string | null; // end of the open support access, if any
}

export interface SupportGrant {
  id: string;
  userId: string;
  userName: string;
  reason: string;
  startsAt: string;
  endsAt: string;
  revokedAt: string | null;
  grantedByName: string;
  status: 'Open' | 'Ended' | 'Stopped';
}

export interface SupportAccessData {
  accounts: SupportAccount[];
  grants: SupportGrant[];
}

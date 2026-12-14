// C3 DEC-06: manager PIN endpoints.
//   POST /api/manager-approval/set-pin    - self-service, RequireManager
//   POST /api/manager-approval/verify-pin - cashier-callable, returns a single-use
//                                            approval token bound to the caller

import apiClient from '../../api/apiClient';
import type {
  SetManagerPinRequest,
  SetManagerPinResponse,
  VerifyManagerPinRequest,
  VerifyManagerPinResponse,
} from '../../types/managerApproval';

export const managerApprovalService = {
  setPin(request: SetManagerPinRequest) {
    return apiClient.post<SetManagerPinResponse>('/manager-approval/set-pin', request);
  },

  verifyPin(request: VerifyManagerPinRequest) {
    return apiClient.post<VerifyManagerPinResponse>('/manager-approval/verify-pin', request);
  },
};
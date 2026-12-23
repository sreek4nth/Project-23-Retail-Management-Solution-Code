// W5 slice 0 (W4 review 5.4): a shop's static, bank-issued UPI QR picture.
export interface UpiQrItem {
  shopId: string;
  currentVpa: string;     // the shop's UPI ID setting now ('' = none)
  currentName: string;
  hasPicture: boolean;
  matchesCurrent: boolean; // the picture was uploaded for the UPI ID set now; only then shown at the counter
  pictureVpa?: string | null;
  pictureName?: string | null;
  imageDataUrl?: string | null;
  width: number;
  height: number;
  uploadedAt?: string | null;
  uploadedBy?: string | null;
}

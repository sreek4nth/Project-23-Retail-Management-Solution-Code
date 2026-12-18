// W1 slice 6a: matches /api/units.
export interface Unit {
  id: string;
  code: string;
  name: string;
  decimalPlaces: number; // 0 to 3
  isActive: boolean;
}

export interface UnitFormData {
  code: string; // used only when creating; the code cannot change later
  name: string;
  decimalPlaces: number;
}

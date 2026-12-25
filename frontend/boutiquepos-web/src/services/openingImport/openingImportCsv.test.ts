import { describe, expect, it } from 'vitest';
import { normaliseDate, parseOpeningCsv } from './openingImportCsv';

describe('opening data CSV (W6-1a)', () => {
  it('maps snake_case headers, keeps text as typed and reads amounts and dates', () => {
    const csv = '\uFEFFMobile,Shop Code,Amount,As Of Date,Reference,unknown\n98470 00001,S2,1200.50,31-03-2026,"OLD,1",x\n98470 00002,,12a,2026-03-31,,\n';
    const { rows, badAmountRows } = parseOpeningCsv(csv);
    expect(rows[0]).toEqual({ rowNumber: 1, mobile: '98470 00001', shopCode: 'S2', amount: 1200.5, asOfDate: '2026-03-31', reference: 'OLD,1' });
    expect(rows[1]).toEqual({ rowNumber: 2, mobile: '98470 00002', asOfDate: '2026-03-31' });
    expect(badAmountRows).toEqual([2]);
  });

  it('turns dd/mm/yyyy into yyyy-mm-dd and leaves anything else for the server to refuse', () => {
    expect(normaliseDate('1/4/2026')).toBe('2026-04-01');
    expect(normaliseDate('2026-04-01')).toBe('2026-04-01');
    expect(normaliseDate('April 1')).toBe('April 1');
  });

  it('gives no rows for an empty file', () => {
    expect(parseOpeningCsv('').rows).toEqual([]);
  });
});

describe('opening stock CSV (W6-1b)', () => {
  it('reads sku, place codes, quantity and unit cost', () => {
    const { rows, badAmountRows } = parseOpeningCsv('sku,shop_code,godown_code,quantity,unit_cost,as_of_date\nPUTTI-20,S1,G1,2.5,640.75,31/03/2026\nBRUSH-4,,,x,10,2026-03-31\n');
    expect(rows[0]).toEqual({ rowNumber: 1, sku: 'PUTTI-20', shopCode: 'S1', godownCode: 'G1', quantity: 2.5, unitCost: 640.75, asOfDate: '2026-03-31' });
    expect(rows[1]).toEqual({ rowNumber: 2, sku: 'BRUSH-4', unitCost: 10, asOfDate: '2026-03-31' });
    expect(badAmountRows).toEqual([2]);
  });
});

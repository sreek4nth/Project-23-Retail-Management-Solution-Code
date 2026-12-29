// W5-05: every date on a screen is an Indian date and time, also when the computer has another language or time zone.
const ZONE = 'Asia/Kolkata';
type When = string | number | Date;

export const showDateTime = (value: When) => new Date(value).toLocaleString('en-IN', { timeZone: ZONE });
export const showDate = (value: When) => new Date(value).toLocaleDateString('en-IN', { timeZone: ZONE });
export const showTime = (value: When) => new Date(value).toLocaleTimeString('en-IN', { timeZone: ZONE });

/** Today (or another moment) in India as yyyy-mm-dd, for date boxes and reports. */
export const indianDay = (value: When = new Date()) => new Date(value).toLocaleDateString('en-CA', { timeZone: ZONE });

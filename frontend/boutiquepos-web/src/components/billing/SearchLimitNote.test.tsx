import { describe, it, expect } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import SearchLimitNote from './SearchLimitNote';

describe('SearchLimitNote', () => {
  it('shows nothing when the list is complete', () => {
    expect(renderToStaticMarkup(<SearchLimitNote count={49} />)).toBe('');
  });

  it('tells the user to type more when the list is full', () => {
    expect(renderToStaticMarkup(<SearchLimitNote count={50} />)).toContain('Showing the first 50 results');
  });
});
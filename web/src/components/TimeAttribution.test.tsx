import { render, screen } from '@testing-library/react';
import { TimeAttribution } from './TimeAttribution';

it('links both external time providers', () => {
  render(<TimeAttribution />);

  expect(screen.getByRole('link', { name: 'timeapi.io' })).toHaveAttribute('href', 'https://timeapi.io');
  expect(screen.getByRole('link', { name: 'time.now' })).toHaveAttribute('href', 'https://time.now');
});

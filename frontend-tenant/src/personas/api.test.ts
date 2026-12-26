import { expect, it } from 'vitest';
import { persona } from '../testing';
import { canCopyPersona } from './api';

const nobody = () => false;
const cloner = (permission: string) => permission === 'personas:clone';

it('offers a copy of package personas only, although others can be read-only too', () => {
  expect(canCopyPersona(cloner, persona('ethan'))).toBe(true);
  expect(canCopyPersona(cloner, persona('ethan', { scope: 'tenant' }))).toBe(false);
  expect(canCopyPersona(nobody, persona('ethan'))).toBe(false);
});

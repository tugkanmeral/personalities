import { describe, expect, it } from 'vitest';
import { chat } from './testing';
import { nameList, partialFailure, shortNameList, unavailable } from './text';

describe('nameList', () => {
  it.each([
    [['A'], 'A'],
    [['A', 'B'], 'A and B'],
    [['A', 'B', 'C'], 'A, B and C'],
  ])('%j', (names, expected) => {
    expect(nameList(names)).toBe(expected);
    expect(shortNameList(names)).toBe(expected);
  });

  it('is cut after three names in the short form', () => {
    expect(shortNameList(['A', 'B', 'C', 'D', 'E'])).toBe('A, B, C and 2 more');
  });
});

describe('notices', () => {
  it('names the persona to ask again', () => {
    expect(partialFailure(['Frank', 'Lily']).text).toBe(
      'Frank and Lily could not answer. The other answers are saved. To ask again, choose "Have Frank reply" in the menu of your message.'
    );
  });

  it.each([
    ['1-on-1', ['ethan'], [], 'Ethan is no longer available in your workspace.'],
    ['group', ['ethan', 'lily'], ['Lily'], 'No longer available in your workspace: Lily.'],
    ['group, unknown who', ['ethan', 'lily'], [], 'A persona is no longer available in your workspace.'],
  ])('says who is unavailable: %s', (_name, participants, missing, expected) => {
    expect(unavailable(chat('c', participants), missing).text).toBe(
      `${expected} You can still read or delete this chat.`
    );
  });
});

import { apiJson } from '@shared/client';
import type { PersonaAnswerResult } from '@shared/types';

export type Answer = Pick<
  PersonaAnswerResult,
  | 'personaId'
  | 'personaName'
  | 'avatarEmoji'
  | 'summaryTagline'
  | 'answer'
  | 'preferenceRanking'
  | 'innerMonologue'
  | 'triggeredFactors'
  | 'hasError'
>;

export interface ArenaApi {
  /** One answer per persona, in the same order. */
  ask(personaIds: string[], question: string, options: string[]): Promise<Answer[]>;
}

export const arenaApi: ArenaApi = {
  async ask(personaIds, question, options) {
    const { results } = await apiJson<{ results: Answer[] }>('/api/arena/ask', {
      method: 'POST',
      body: { personaIds, question, options },
    });
    return results;
  },
};

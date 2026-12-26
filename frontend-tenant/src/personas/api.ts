import { apiJson } from '@shared/client';
import type { PersonaCharacter } from '@shared/types';

export interface PersonaSummary
  extends Pick<PersonaCharacter, 'name' | 'avatarEmoji' | 'summaryTagline' | 'labels'> {
  id: string;
}

export interface PersonaApi {
  list(): Promise<PersonaSummary[]>;
}

export const personaApi: PersonaApi = {
  list: () => apiJson('/api/personas'),
};

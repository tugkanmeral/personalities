// Without look-alikes (0/O, 1/l/I), because the password may be read out or typed by hand.
const ALPHABET = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789-_!@#%';
const GENERATED_LENGTH = 16;

export function generatePassword(): string {
  // Values above the largest multiple of the alphabet size are dropped, so every character is equally likely.
  const limit = 256 - (256 % ALPHABET.length);
  let password = '';
  while (password.length < GENERATED_LENGTH) {
    for (const byte of crypto.getRandomValues(new Uint8Array(GENERATED_LENGTH))) {
      if (byte < limit && password.length < GENERATED_LENGTH) password += ALPHABET[byte % ALPHABET.length];
    }
  }
  return password;
}

export const MIN_PASSWORD_LENGTH = 10;

/** Light check only; the server decides what a valid address is. */
export function emailError(email: string): string | undefined {
  return /^[^\s@]+@[^\s@]+$/.test(email.trim()) ? undefined : 'Enter a valid email address.';
}

export function passwordError(password: string): string | undefined {
  return password.length >= MIN_PASSWORD_LENGTH ? undefined : `Use at least ${MIN_PASSWORD_LENGTH} characters.`;
}

export function requiredError(value: string): string | undefined {
  return value.trim() ? undefined : 'This field is required.';
}

export function hasErrors(errors: object): boolean {
  return Object.values(errors).some(Boolean);
}

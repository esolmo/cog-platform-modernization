'use strict';

import { z } from 'zod';

/**
 * An agent's or customer's login name, as accounts-service accepts it: 3 to 10 letters, digits,
 * '.', '_' or '-' (10 is the database column, 3 auth-service's minimum).
 */
export const accountLoginName = z
  .string()
  .trim()
  .min(3, 'At least 3 characters')
  .max(10, 'Max 10 characters')
  .regex(/^[A-Za-z0-9._-]+$/, "Only letters, digits, '.', '_' and '-'");

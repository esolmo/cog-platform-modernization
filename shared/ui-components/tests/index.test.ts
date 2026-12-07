'use strict'

import { describe, it, expect } from 'vitest'
import * as library from '../src/index'

describe('package entry point', () => {
  it('exports every component and the cn helper', () => {
    for (const name of [
      'Alert', 'Badge', 'Button', 'DataTable', 'FormField', 'Input',
      'LoadingSpinner', 'Modal', 'NavBar', 'PageHeader', 'cn',
    ]) {
      expect(library, name).toHaveProperty(name)
    }
  })
})

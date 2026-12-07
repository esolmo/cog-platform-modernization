'use strict'

import { describe, it, expect } from 'vitest'
import { render, screen } from '@testing-library/react'
import React from 'react'
import { LoadingSpinner } from '../../src/components/LoadingSpinner'

describe('LoadingSpinner', () => {
  it('is a status with a default label for screen readers', () => {
    render(<LoadingSpinner />)
    expect(screen.getByRole('status')).toHaveTextContent('Loading…')
  })

  it('uses a custom label', () => {
    render(<LoadingSpinner label="Fetching wagers" />)
    expect(screen.getByRole('status')).toHaveTextContent('Fetching wagers')
  })

  it.each([
    ['sm', 'h-4'],
    ['md', 'h-8'],
    ['lg', 'h-12'],
  ] as const)('sizes the icon for %s', (size, heightClass) => {
    const { container } = render(<LoadingSpinner size={size} />)
    expect(container.querySelector('svg')).toHaveClass(heightClass)
  })

  it('hides the icon from assistive technology', () => {
    const { container } = render(<LoadingSpinner />)
    expect(container.querySelector('svg')).toHaveAttribute('aria-hidden', 'true')
  })

  it('merges a custom class', () => {
    render(<LoadingSpinner className="py-10" />)
    expect(screen.getByRole('status')).toHaveClass('flex', 'py-10')
  })
})

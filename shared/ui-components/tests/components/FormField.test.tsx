'use strict'

import { describe, it, expect } from 'vitest'
import { render, screen } from '@testing-library/react'
import React from 'react'
import { FormField } from '../../src/components/FormField'

describe('FormField', () => {
  it('labels its control through htmlFor', () => {
    render(<FormField label="Login" htmlFor="login"><input id="login" /></FormField>)
    expect(screen.getByLabelText('Login')).toBeInTheDocument()
  })

  it('marks a required field with an asterisk, and an optional one without', () => {
    const { rerender } = render(<FormField label="Name" required><input /></FormField>)
    expect(screen.getByText('*')).toBeInTheDocument()
    rerender(<FormField label="Name"><input /></FormField>)
    expect(screen.queryByText('*')).not.toBeInTheDocument()
  })

  it('shows the hint while there is no error', () => {
    render(<FormField label="Amount" hint="Whole dollars"><input /></FormField>)
    expect(screen.getByText('Whole dollars')).toBeInTheDocument()
  })

  it('shows the error instead of the hint', () => {
    render(<FormField label="Amount" hint="Whole dollars" error="Required"><input /></FormField>)
    expect(screen.getByText('Required')).toHaveClass('text-red-400')
    expect(screen.queryByText('Whole dollars')).not.toBeInTheDocument()
  })

  it('shows neither when it has no hint and no error', () => {
    const { container } = render(<FormField label="Amount"><input /></FormField>)
    expect(container.querySelectorAll('p')).toHaveLength(0)
  })

  it('merges a custom class', () => {
    const { container } = render(<FormField label="A" className="mt-8"><input /></FormField>)
    expect(container.firstChild).toHaveClass('space-y-1', 'mt-8')
  })
})

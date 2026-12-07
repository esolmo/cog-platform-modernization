'use strict'

import { describe, it, expect } from 'vitest'
import { render, screen } from '@testing-library/react'
import React from 'react'
import { Input } from '../../src/components/Input'

describe('Input', () => {
  it('renders input element', () => {
    render(<Input placeholder="Enter value" />)
    expect(screen.getByPlaceholderText('Enter value')).toBeInTheDocument()
  })

  it('shows error message', () => {
    render(<Input error="Required field" />)
    expect(screen.getByText('Required field')).toBeInTheDocument()
  })

  it('applies red border on error', () => {
    render(<Input error="Bad input" />)
    expect(screen.getByRole('textbox').className).toContain('border-red-500')
  })

  it('renders prefix character', () => {
    render(<Input prefix="$" placeholder="Amount" />)
    expect(screen.getByText('$')).toBeInTheDocument()
  })

  it('passes through standard input attributes', () => {
    render(<Input type="email" required placeholder="Email" />)
    const input = screen.getByPlaceholderText('Email')
    expect(input).toHaveAttribute('type', 'email')
    expect(input).toBeRequired()
  })

  it('has a normal border and no message without an error', () => {
    const { container } = render(<Input placeholder="Amount" />)
    expect(screen.getByPlaceholderText('Amount')).toHaveClass('border-gray-600')
    expect(container.querySelector('p')).toBeNull()
  })

  it('pads the text only when there is a prefix', () => {
    const { rerender } = render(<Input placeholder="Amount" />)
    expect(screen.getByPlaceholderText('Amount')).toHaveClass('px-3')
    rerender(<Input placeholder="Amount" prefix="$" />)
    expect(screen.getByPlaceholderText('Amount')).toHaveClass('pl-7')
  })

  it('forwards its ref to the input element', () => {
    const ref = React.createRef<HTMLInputElement>()
    render(<Input ref={ref} />)
    expect(ref.current).toBeInstanceOf(HTMLInputElement)
  })
})

'use strict'

import { describe, it, expect, vi } from 'vitest'
import { render, screen, fireEvent } from '@testing-library/react'
import React from 'react'
import { Modal } from '../../src/components/Modal'

describe('Modal', () => {
  it('renders nothing when open=false', () => {
    render(<Modal open={false} onClose={vi.fn()}><p>Content</p></Modal>)
    expect(screen.queryByText('Content')).not.toBeInTheDocument()
  })

  it('renders children when open=true', () => {
    render(<Modal open onClose={vi.fn()}><p>Modal body</p></Modal>)
    expect(screen.getByText('Modal body')).toBeInTheDocument()
  })

  it('renders title when provided', () => {
    render(<Modal open onClose={vi.fn()} title="Confirm Action"><p>body</p></Modal>)
    expect(screen.getByText('Confirm Action')).toBeInTheDocument()
  })

  it('calls onClose when close button is clicked', () => {
    const onClose = vi.fn()
    render(<Modal open onClose={onClose} title="Test"><p>x</p></Modal>)
    fireEvent.click(screen.getByRole('button', { name: /close modal/i }))
    expect(onClose).toHaveBeenCalledOnce()
  })

  it('calls onClose when Escape is pressed', () => {
    const onClose = vi.fn()
    render(<Modal open onClose={onClose}><p>content</p></Modal>)
    fireEvent.keyDown(window, { key: 'Escape' })
    expect(onClose).toHaveBeenCalledOnce()
  })

  it('calls onClose when backdrop is clicked', () => {
    const onClose = vi.fn()
    render(<Modal open onClose={onClose}><p>content</p></Modal>)
    const dialog = screen.getByRole('dialog')
    fireEvent.click(dialog)
    expect(onClose).toHaveBeenCalledOnce()
  })

  it('does not close on a click inside the dialog body', () => {
    const onClose = vi.fn()
    render(<Modal open onClose={onClose}><p>content</p></Modal>)
    fireEvent.click(screen.getByText('content'))
    expect(onClose).not.toHaveBeenCalled()
  })

  it('ignores keys other than Escape', () => {
    const onClose = vi.fn()
    render(<Modal open onClose={onClose}><p>content</p></Modal>)
    fireEvent.keyDown(window, { key: 'Enter' })
    expect(onClose).not.toHaveBeenCalled()
  })

  it('does not listen for Escape while closed, and stops listening once closed', () => {
    const onClose = vi.fn()
    const { rerender } = render(<Modal open={false} onClose={onClose}><p>x</p></Modal>)
    fireEvent.keyDown(window, { key: 'Escape' })
    rerender(<Modal open onClose={onClose}><p>x</p></Modal>)
    rerender(<Modal open={false} onClose={onClose}><p>x</p></Modal>)
    fireEvent.keyDown(window, { key: 'Escape' })
    expect(onClose).not.toHaveBeenCalled()
  })

  it('is labelled by its title, and has no close button or label without one', () => {
    const { rerender } = render(<Modal open onClose={vi.fn()} title="Edit game"><p>x</p></Modal>)
    expect(screen.getByRole('dialog')).toHaveAttribute('aria-labelledby', 'modal-title')
    rerender(<Modal open onClose={vi.fn()}><p>x</p></Modal>)
    expect(screen.getByRole('dialog')).not.toHaveAttribute('aria-labelledby')
    expect(screen.queryByRole('button', { name: /close modal/i })).not.toBeInTheDocument()
  })

  it.each([['sm', 'max-w-sm'], ['md', 'max-w-md'], ['lg', 'max-w-lg']] as const)('sizes the panel for %s', (size, cls) => {
    render(<Modal open onClose={vi.fn()} size={size}><p>body</p></Modal>)
    expect(screen.getByText('body').parentElement).toHaveClass(cls)
  })
})

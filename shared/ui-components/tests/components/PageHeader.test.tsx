'use strict'

import { describe, it, expect } from 'vitest'
import { render, screen } from '@testing-library/react'
import React from 'react'
import { PageHeader } from '../../src/components/PageHeader'

describe('PageHeader', () => {
  it('renders the title as the page heading', () => {
    render(<PageHeader title="Games" />)
    expect(screen.getByRole('heading', { level: 1, name: 'Games' })).toBeInTheDocument()
  })

  it('renders the subtitle and actions when given', () => {
    render(<PageHeader title="Games" subtitle="All sports" actions={<button>New game</button>} />)
    expect(screen.getByText('All sports')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'New game' })).toBeInTheDocument()
  })

  it('renders only the title without them', () => {
    const { container } = render(<PageHeader title="Games" />)
    expect(container.querySelector('p')).toBeNull()
    expect(screen.queryByRole('button')).not.toBeInTheDocument()
  })

  it('merges a custom class', () => {
    const { container } = render(<PageHeader title="Games" className="mb-6" />)
    expect(container.firstChild).toHaveClass('flex', 'mb-6')
  })
})

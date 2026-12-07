'use strict'

import { describe, it, expect } from 'vitest'
import { render, screen } from '@testing-library/react'
import React from 'react'
import { NavBar } from '../../src/components/NavBar'

describe('NavBar', () => {
  it('renders the brand', () => {
    render(<NavBar brand={<span>COG</span>} />)
    expect(screen.getByText('COG')).toBeInTheDocument()
  })

  it('renders each link with its href and highlights the active one', () => {
    render(
      <NavBar
        brand="COG"
        links={[
          { label: 'Games', href: '/games', active: true },
          { label: 'Wagers', href: '/wagers' },
        ]}
      />,
    )
    const games = screen.getByRole('link', { name: 'Games' })
    const wagers = screen.getByRole('link', { name: 'Wagers' })
    expect(games).toHaveAttribute('href', '/games')
    expect(games).toHaveClass('text-yellow-400')
    expect(wagers).toHaveClass('text-gray-400')
    expect(wagers).not.toHaveClass('text-yellow-400')
  })

  it('renders no link list when links are missing or empty', () => {
    const { rerender } = render(<NavBar brand="COG" />)
    expect(screen.queryByRole('list')).not.toBeInTheDocument()
    rerender(<NavBar brand="COG" links={[]} />)
    expect(screen.queryByRole('list')).not.toBeInTheDocument()
  })

  it('renders actions only when given', () => {
    const { rerender } = render(<NavBar brand="COG" actions={<button>Sign out</button>} />)
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeInTheDocument()
    rerender(<NavBar brand="COG" />)
    expect(screen.queryByRole('button')).not.toBeInTheDocument()
  })

  it('merges a custom class', () => {
    render(<NavBar brand="COG" className="sticky" />)
    expect(screen.getByRole('navigation')).toHaveClass('bg-gray-800', 'sticky')
  })
})

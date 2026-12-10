import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import { contrastRatio, WCAG } from './contrast'

const css = readFileSync(resolve(__dirname, '../index.css'), 'utf8')

function token(name: string): string {
  const match = new RegExp(`--${name}:\\s*(#[0-9a-fA-F]{6})`).exec(css)
  if (!match) throw new Error(`Missing --${name}`)
  return match[1]
}

describe('contrastRatio', () => {
  it('is 21 for black on white', () => {
    expect(contrastRatio('#000000', '#ffffff')).toBeCloseTo(21, 5)
  })

  it('is 1 for the same color', () => {
    expect(contrastRatio('#2f5bd3', '#2f5bd3')).toBe(1)
  })

  it('rejects other formats', () => {
    expect(() => contrastRatio('red', '#ffffff')).toThrow()
  })
})

describe('design tokens meet WCAG AA', () => {
  it.each([
    ['c-text', 'c-bg'],
    ['c-text', 'c-surface'],
    ['c-text-muted', 'c-bg'],
    ['c-text-muted', 'c-surface'],
    ['c-text-muted', 'c-surface-2'],
    ['c-accent', 'c-bg'],
    ['c-accent-hover', 'c-accent-soft'],
    ['c-danger', 'c-bg'],
    ['c-danger', 'c-danger-soft'],
    ['c-success', 'c-bg'],
    ['c-rail-text', 'c-rail'],
  ])('text --%s on --%s', (foreground, background) => {
    expect(contrastRatio(token(foreground), token(background))).toBeGreaterThanOrEqual(WCAG.text)
  })

  it.each([
    ['c-focus-ring', 'c-bg'],
    ['c-focus-ring', 'c-surface'],
    ['c-focus-ring', 'c-accent-soft'],
    ['c-focus', 'c-rail'],
  ])('focus ring --%s on --%s', (ring, background) => {
    expect(contrastRatio(token(ring), token(background))).toBeGreaterThanOrEqual(WCAG.ui)
  })

  it.each([
    ['#ffffff', 'c-accent'],
    ['#ffffff', 'c-danger'],
  ])('text %s on --%s', (foreground, background) => {
    expect(contrastRatio(foreground, token(background))).toBeGreaterThanOrEqual(WCAG.text)
  })
})

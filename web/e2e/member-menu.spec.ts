import { expect, test } from '@playwright/test'
import { signInViaApi } from './support'

for (const width of [390, 1440]) {
  for (const colorScheme of ['light', 'dark'] as const) {
    test(`成員選單對齊與互動 ${width} ${colorScheme}`, async ({ page }) => {
      const member = await signInViaApi(page)
      await page.setViewportSize({ width, height: 844 })
      await page.emulateMedia({ colorScheme })
      await page.goto('/lessons')
      const trigger = page.getByRole('button', { name: `${member.name}的頭像選單` })
      await trigger.click()
      const menu = page.locator('#member-menu')
      const avatar = menu.getByRole('button', { name: '換頭像', exact: true })
      const switchMember = menu.getByRole('link', { name: '切換成員', exact: true })
      const metrics = await menu.locator('button, a').evaluateAll(items => items.map(item => {
        const style = getComputedStyle(item)
        const box = item.getBoundingClientRect()
        return { height: box.height, top: box.top, bottom: box.bottom, width: box.width,
          align: style.textAlign, justify: style.justifyContent, weight: style.fontWeight,
          decoration: style.textDecorationLine, border: style.borderWidth,
          icon: item.querySelectorAll('svg').length }
      }))
      expect(metrics).toHaveLength(2)
      for (const item of metrics) {
        expect(item.height).toBeGreaterThanOrEqual(44)
        expect(item.align).toBe('center')
        expect(item.justify).toBe('center')
        expect(item.decoration).toBe('none')
        expect(item.border).toBe('0px')
        expect(item.icon).toBe(1)
      }
      expect(metrics[1]!.top - metrics[0]!.bottom).toBeGreaterThanOrEqual(8)
      expect(metrics[0]!.weight).toBe(metrics[1]!.weight)
      expect(metrics[0]!.width).toBe(metrics[1]!.width)
      await expect(menu).toBeInViewport()
      // 兩種原生元素共用滑過與按下樣式。
      const hoverColors: string[] = []
      const activeColors: string[] = []
      for (const item of [avatar, switchMember]) {
        await item.hover()
        hoverColors.push(await item.evaluate(el => getComputedStyle(el).backgroundColor))
        await page.mouse.down()
        activeColors.push(await item.evaluate(el => getComputedStyle(el).backgroundColor))
        await page.mouse.move(0, 400)
        await page.mouse.up()
      }
      expect(hoverColors[0]).toBe(hoverColors[1])
      expect(activeColors[0]).toBe(activeColors[1])
      expect(activeColors[0]).not.toBe(hoverColors[0])
      await trigger.focus()
      await page.keyboard.press('Tab')
      await expect(avatar).toBeFocused()
      await expect(avatar).toHaveCSS('outline-style', 'solid')
      await page.keyboard.press('Tab')
      await expect(switchMember).toBeFocused()
      await expect(switchMember).toHaveCSS('outline-style', 'solid')
      await page.keyboard.press('Escape')
      await expect(menu).toHaveCount(0)
      await expect(trigger).toBeFocused()
      await trigger.click()
      await avatar.click()
      await expect(page.getByRole('dialog')).toBeVisible()
      await page.keyboard.press('Escape')
      await trigger.click()
      await page.getByRole('heading', { level: 1 }).click()
      await expect(menu).toHaveCount(0)
      await trigger.click()
      await menu.getByRole('link').click()
      await expect(page).toHaveURL(/\/members$/)
    })
  }
}

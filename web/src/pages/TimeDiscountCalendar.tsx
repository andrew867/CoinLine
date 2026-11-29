import { useState } from 'react'
import { discountZones, formatDiscountWindow, previewTimeDiscount, type DiscountPayment, type DiscountValue, type DiscountZone } from './timeDiscountPreview'
import { DiscountCompanionReference } from './DiscountCompanionReference'

const zoneLabels: Record<DiscountZone, string> = { local: 'Local', intra: 'Intra-area', inter: 'Inter-area', international: 'International' }
const paymentLabels = ['Disabled', 'Coins', 'Cards', 'Coins and cards']

function localDate() {
  const today = new Date()
  return `${String(today.getFullYear()).padStart(4, '0')}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`
}

export function TimeDiscountCalendar({ value, setId, revision }: { value: DiscountValue; setId: string; revision: number }) {
  const [date, setDate] = useState(localDate)
  const [time, setTime] = useState('12:00')
  const [zone, setZone] = useState<DiscountZone>('local')
  const [payment, setPayment] = useState<DiscountPayment>('coin')
  const preview = previewTimeDiscount(value, date, time, zone, payment)
  return <details className="table-config-panel discount-calendar" open>
    <summary>Time-of-day and holiday schedule preview</summary>
    <p>Choose an example date and time on the phone’s local clock. The preview identifies an ordinary same-day configured period and checks its call-zone and payment fields. It uses staged table edits and does not establish terminal selection, calculate a quote, change the table, or read the phone’s clock.</p>
    <div className="table-config-selectors">
      <label>Preview date<input type="date" value={date} onChange={event => setDate(event.target.value)} /></label>
      <label>Preview time<input type="time" value={time} onChange={event => setTime(event.target.value)} /></label>
      <label>Preview call zone<select value={zone} onChange={event => setZone(event.target.value as DiscountZone)}>
        {discountZones.map(item => <option key={item} value={item}>{zoneLabels[item]}</option>)}
      </select></label>
      <label>Preview payment<select value={payment} onChange={event => setPayment(event.target.value as DiscountPayment)}>
        <option value="coin">Coin</option><option value="card">Card</option>
      </select></label>
    </div>
    <div aria-live="polite">
      {preview.kind === 'unavailable' ? <p>{preview.message}</p> : <>
        <dl className="native-table-summary">
          <div><dt>Calendar category</dt><dd>{preview.day}{preview.holidaySlots.length > 0 ? ` (holiday ${preview.holidaySlots.join(', ')})` : ''}</dd></div>
          {preview.periods.map(period => <div key={period.number}><dt>Period {period.number}</dt><dd>{formatDiscountWindow(period.window)}</dd></div>)}
        </dl>
        {preview.invalidHolidaySlots.length > 0 && <p>Review invalid holiday entries: {preview.invalidHolidaySlots.join(', ')}. Their original values are retained.</p>}
        {preview.overlap && <p>These periods overlap. Review their order before relying on the configuration; terminal precedence is not established.</p>}
        {preview.selection.kind !== 'matched' ? <p>{preview.selection.message}</p> : <>
          <dl className="native-table-summary">
            <div><dt>Configured schedule candidate</dt><dd>Period {preview.selection.period}</dd></div>
            <div><dt>Configured discount reference</dt><dd>{preview.selection.discountIndex === null || preview.selection.discountIndex > 9
              ? 'Unknown or unsupported index' : `MT93 discount ${preview.selection.discountIndex + 1}`}</dd></div>
            <div><dt>Configured payment</dt><dd>{preview.selection.paymentMask === null ? 'Unavailable' : paymentLabels[preview.selection.paymentMask]}</dd></div>
          </dl>
          <p>{preview.selection.eligible === true ? 'The configured MT152 payment mask includes this payment and references a discount row.'
            : preview.selection.eligible === false ? 'The configured period does not enable this payment.'
              : 'The configured payment or discount reference cannot be interpreted from the current fields.'}</p>
          {preview.selection.terminalSelectionUnverified && <p role="status">{preview.selection.period === 2
            ? 'Period 2 selection is not qualified. A tested graphical holiday schedule did not apply its enabled second-period discount even with ordered daily intervals.'
            : 'Partial-day first-period selection is not qualified. Tested graphical Sunday and holiday schedules did not apply the enabled 02:00 to 08:00 first-period discount; their all-day controls did.'} Review the actual target before relying on this candidate.</p>}
          {preview.selection.eligible === true && preview.selection.discountIndex !== null && preview.selection.discountIndex <= 9 &&
            <DiscountCompanionReference setId={setId} revision={revision} index={preview.selection.discountIndex} zone={zone} />}
        </>}
      </>}
    </div>
    <p>Holiday dates recur by month and day. Use increasing same-day times and start an active second period after the first ends. Reversed times are retained but not interpreted as overnight selection. The same-day preview excludes the upper time boundary. Verify the installed MT93 table and actual terminal behavior before relying on discounts.</p>
  </details>
}

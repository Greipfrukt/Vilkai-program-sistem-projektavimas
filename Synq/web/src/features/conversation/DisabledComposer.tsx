import { Button } from '../../components/Button'

export function DisabledComposer({ text }: { text: string }) {
  return (
    <div className="composer composer--disabled">
      <textarea className="composer__input" rows={1} disabled placeholder={text} aria-label="Message" />
      <div className="composer__footer composer__footer--end">
        <Button type="button" size="sm" disabled>
          Send
        </Button>
      </div>
    </div>
  )
}

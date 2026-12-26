import { type FormEvent, type ReactNode, useRef, useState } from 'react';
import { Copy, Ellipsis, MessagesSquare, Pencil, Plus, Trash2 } from 'lucide-react';
import { usePageTitle } from '../shell/usePageTitle';
import { Badge } from '../ui/Badge';
import { Banner } from '../ui/Banner';
import { Button } from '../ui/Button';
import { Dialog } from '../ui/Dialog';
import { EmptyState } from '../ui/EmptyState';
import { IconButton } from '../ui/IconButton';
import { Menu } from '../ui/Menu';
import { Select } from '../ui/Select';
import { Spinner } from '../ui/Spinner';
import { TextField } from '../ui/TextField';
import { ToastProvider, useToast } from '../ui/Toast';

/** Every base component in its states, for development and testing only. */
export function ComponentGallery() {
  usePageTitle('Components');
  return (
    <ToastProvider>
      <main className="mx-auto max-w-3xl space-y-12 px-4 py-16">
        <h1 className="text-2xl font-semibold tracking-tight">Components</h1>
        <Buttons />
        <Fields />
        <Dialogs />
        <Menus />
        <Toasts />
        <Section title="Badge">
          <Badge tone="neutral">Neutral</Badge>
          <Badge tone="accent">Accent</Badge>
          <Badge tone="success">Success</Badge>
          <Badge tone="warning">Warning</Badge>
          <Badge tone="danger">Danger</Badge>
        </Section>
        <Section title="Banner">
          <div className="w-full space-y-3">
            <Banner tone="info">Something worth knowing.</Banner>
            <Banner tone="warning" action={<Button size="sm">Action</Button>}>
              Something that needs attention, with an action beside it.
            </Banner>
            <Banner tone="danger">Something failed.</Banner>
          </div>
        </Section>
        <Section title="Spinner">
          <Spinner />
          <Spinner size="md" />
          <Spinner label="Loading…" />
        </Section>
        <Section title="EmptyState">
          <div className="w-full rounded-lg border bg-surface shadow-card">
            <EmptyState
              icon={<MessagesSquare />}
              title="Nothing here yet"
              text="A short sentence says what will appear here."
              action={<Button variant="primary">Action</Button>}
            />
          </div>
        </Section>
      </main>
      <EdgeMenus />
    </ToastProvider>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section>
      <h2 className="mb-4 border-b pb-2 text-lg font-semibold">{title}</h2>
      <div className="flex flex-wrap items-center gap-3">{children}</div>
    </section>
  );
}

function Buttons() {
  return (
    <>
      <Section title="Button">
        <Button variant="primary">Primary</Button>
        <Button>Secondary</Button>
        <Button variant="ghost">Ghost</Button>
        <Button variant="danger">Danger</Button>
        <Button icon={<Plus />}>With icon</Button>
        <Button size="sm">Small</Button>
        <Button disabled>Disabled</Button>
        <Button variant="primary" loading>
          Loading
        </Button>
      </Section>
      <Section title="IconButton">
        <IconButton label="Edit" icon={<Pencil />} />
        <IconButton label="Copy" icon={<Copy />} variant="secondary" />
        <IconButton label="Delete" icon={<Trash2 />} disabled />
      </Section>
    </>
  );
}

const OPTIONS = [
  { value: 'a', label: 'First option' },
  { value: 'b', label: 'Second option' },
  { value: 'c', label: 'Disabled option', disabled: true },
];

function Fields() {
  return (
    <Section title="TextField and Select">
      <div className="grid w-full gap-5 sm:grid-cols-2">
        <TextField label="Plain field" placeholder="Placeholder" />
        <TextField label="Field with hint" hint="A short hint." />
        <TextField label="Field with error" hint="A short hint." error="This field is required." />
        <TextField label="Disabled field" defaultValue="Value" disabled />
        <Select label="Select with hint" options={OPTIONS} hint="A short hint." />
        <Select label="Select with error" options={OPTIONS} error="Choose another option." />
      </div>
    </Section>
  );
}

function Dialogs() {
  const [open, setOpen] = useState<'simple' | 'form' | 'long' | null>(null);
  const close = () => setOpen(null);
  return (
    <Section title="Dialog">
      <Button onClick={() => setOpen('simple')}>Open dialog</Button>
      <Button onClick={() => setOpen('form')}>Open form dialog</Button>
      <Button onClick={() => setOpen('long')}>Open long dialog</Button>
      {open === 'simple' && (
        <Dialog title="Simple dialog" onClose={close} footer={<Button onClick={close}>Done</Button>}>
          <p>Text, a menu and a close button.</p>
          <div className="mt-4">
            <SampleMenu label="Menu in dialog" />
          </div>
        </Dialog>
      )}
      {open === 'form' && <FormDialog onClose={close} />}
      {open === 'long' && (
        <Dialog title="Long dialog" size="md" onClose={close} footer={<Button onClick={close}>Done</Button>}>
          {Array.from({ length: 40 }, (_, i) => (
            <p key={i}>Line {i + 1} of a text that is longer than the window.</p>
          ))}
        </Dialog>
      )}
    </Section>
  );
}

function FormDialog({ onClose }: { onClose: () => void }) {
  const [name, setName] = useState('');
  const [error, setError] = useState<string>();
  const [saving, setSaving] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);

  function handleSubmit(e: FormEvent) {
    e.preventDefault();
    if (!name.trim()) {
      setError('This field is required.');
      nameRef.current?.focus();
      return;
    }
    setError(undefined);
    setSaving(true);
    setTimeout(() => setSaving(false), 4000);
  }

  return (
    <Dialog
      title="Form dialog"
      onClose={onClose}
      busy={saving}
      initialFocusRef={nameRef}
      footer={
        <>
          <Button onClick={onClose} disabled={saving}>
            Cancel
          </Button>
          <Button type="submit" form="gallery-form" variant="primary" loading={saving}>
            Save (busy for 4 s)
          </Button>
        </>
      }
    >
      <form id="gallery-form" onSubmit={handleSubmit}>
        <TextField ref={nameRef} label="Name" value={name} onChange={(e) => setName(e.target.value)} error={error} />
      </form>
    </Dialog>
  );
}

function SampleMenu({ label, placement }: { label: string; placement?: 'top-start' | 'bottom-end' }) {
  const [dialogOpen, setDialogOpen] = useState(false);
  return (
    <>
      <Menu
        label={label}
        placement={placement}
        trigger={(props) => <IconButton {...props} label={label} icon={<Ellipsis />} variant="secondary" />}
        items={[
          { label: 'Open dialog', icon: <Pencil />, onSelect: () => setDialogOpen(true) },
          { label: 'Not available', icon: <Copy />, onSelect: () => {}, disabled: true },
          { label: 'Do nothing', onSelect: () => {} },
          { label: 'Delete', icon: <Trash2 />, onSelect: () => {}, tone: 'danger' },
        ]}
      />
      {dialogOpen && (
        <Dialog title="Opened from a menu" onClose={() => setDialogOpen(false)}>
          <p>Closing returns the focus to the menu button.</p>
        </Dialog>
      )}
    </>
  );
}

function Menus() {
  return (
    <Section title="Menu">
      <SampleMenu label="Menu below" />
      <SampleMenu label="Menu above" placement="top-start" />
      <div className="h-32 w-full overflow-y-auto rounded-md border bg-surface p-3">
        {Array.from({ length: 6 }, (_, i) => (
          <div key={i} className="flex items-center justify-between border-b py-2">
            Row {i + 1} in a scrolling list
            <SampleMenu label={`Menu of row ${i + 1}`} />
          </div>
        ))}
      </div>
    </Section>
  );
}

function EdgeMenus() {
  return (
    <>
      <div className="fixed top-2 left-2">
        <SampleMenu label="Menu top left" />
      </div>
      <div className="fixed top-2 right-2">
        <SampleMenu label="Menu top right" placement="top-start" />
      </div>
      <div className="fixed bottom-2 left-2">
        <SampleMenu label="Menu bottom left" />
      </div>
      <div className="fixed right-2 bottom-2">
        <SampleMenu label="Menu bottom right" placement="top-start" />
      </div>
    </>
  );
}

function Toasts() {
  const { showToast } = useToast();
  return (
    <Section title="Toast">
      <Button onClick={() => showToast({ kind: 'success', text: 'Changes saved.' })}>Show success</Button>
      <Button onClick={() => showToast({ kind: 'error', text: 'The changes could not be saved. Please try again.' })}>
        Show error
      </Button>
    </Section>
  );
}

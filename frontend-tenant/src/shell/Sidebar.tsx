import { useRef } from 'react';
import { ChartColumn, type LucideIcon, MessagesSquare, Package, SquarePen, UsersRound, UserRoundCog } from 'lucide-react';
import { NavLink } from 'react-router';
import { ChatHistory } from '../chat/ChatHistory';
import { useSession } from '../session/SessionProvider';
import { buttonClass } from '../ui/Button';
import { Wordmark } from '../ui/Logo';
import { AccountMenu } from './AccountMenu';
import { allowedPages, type PagePath } from './pages';

const ICONS: Record<PagePath, LucideIcon> = {
  '/chat': SquarePen,
  '/arena': MessagesSquare,
  '/personas': UsersRound,
  '/overview': ChartColumn,
  '/settings/packages': Package,
  '/settings/team': UserRoundCog,
};

interface SidebarProps {
  onNavigate?: () => void;
  onChangePassword: () => void;
}

export function Sidebar({ onNavigate, onChangePassword }: SidebarProps) {
  const { hasPermission } = useSession();
  const pages = allowedPages(hasPermission);
  const newChat = pages.find((page) => page.path === '/chat');
  const newChatRef = useRef<HTMLAnchorElement>(null);

  return (
    <div className="flex h-full flex-col">
      <div className="flex h-14 shrink-0 items-center px-4">
        <Wordmark />
      </div>
      {newChat && (
        <div className="shrink-0 px-3 pt-2 pb-1">
          <NavLink
            ref={newChatRef}
            to={newChat.path}
            end
            onClick={onNavigate}
            className={`${buttonClass('primary')} w-full`}
          >
            <SquarePen aria-hidden />
            {newChat.label}
          </NavLink>
        </div>
      )}
      <div className="min-h-0 flex-1 overflow-y-auto px-3 py-2">
        <nav aria-label="Main">
          <ul className="space-y-0.5">
            {pages
              .filter((page) => page !== newChat)
              .map(({ path, label }) => {
                const Icon = ICONS[path];
                return (
                  <li key={path}>
                    <NavLink
                      to={path}
                      onClick={onNavigate}
                      className={({ isActive }) =>
                        `flex h-11 items-center gap-3 rounded-md px-3 text-sm transition-colors hover:bg-surface-hover md:h-9 ${
                          isActive ? 'bg-surface-hover font-medium' : ''
                        }`
                      }
                    >
                      <Icon aria-hidden className="size-4 shrink-0 text-text-muted" />
                      {label}
                    </NavLink>
                  </li>
                );
              })}
          </ul>
        </nav>
        {newChat && <ChatHistory onNavigate={onNavigate} newChatRef={newChatRef} />}
      </div>
      <div className="shrink-0 border-t p-2">
        <AccountMenu onChangePassword={onChangePassword} />
      </div>
    </div>
  );
}

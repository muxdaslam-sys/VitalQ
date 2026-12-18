import { ChangeDetectionStrategy, Component, Input } from '@angular/core';

@Component({
  selector: 'app-brand-logo',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div [class]="containerClass + ' bg-gradient-to-br from-teal-600 to-sky-600 flex items-center justify-center shadow-md shadow-teal-600/20 border border-teal-400/30 shrink-0'">
      <svg class="w-3/5 h-3/5" viewBox="0 0 32 32" fill="none" aria-hidden="true">
        <path d="M4 16h5.5l2.5-6 4 12 3-8 2 4.5 2-2.5H28" stroke="#ffffff" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" />
        <circle cx="28" cy="16" r="1.5" fill="#ffffff" />
      </svg>
    </div>
  `
})
export class BrandLogoComponent {
  @Input() containerClass = 'w-9 h-9 rounded-xl';
}

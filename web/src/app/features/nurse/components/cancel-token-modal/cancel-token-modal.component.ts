import { ChangeDetectionStrategy, Component, EventEmitter, Input, OnChanges, Output, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TeleportToBodyDirective } from '../../../../shared/directives/teleport.directive';

@Component({
  selector: 'app-cancel-token-modal',
  standalone: true,
  imports: [CommonModule, FormsModule, TeleportToBodyDirective],
  templateUrl: './cancel-token-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class CancelTokenModalComponent implements OnChanges {
  @Input({ required: true }) patientName!: string;
  @Input() tokenNumber?: string;
  @Input() defaultReason = 'Patient departed before vitals intake';
  @Input() isSubmitting = false;

  @Output() close = new EventEmitter<void>();
  @Output() confirm = new EventEmitter<string>();

  reasonText = signal('');

  readonly quickReasons = [
    'Transferred to Casualty / Emergency Ward',
    'Patient departed before vitals intake',
    'Duplicate booking / Rescheduled'
  ];

  ngOnChanges(): void {
    this.reasonText.set(this.defaultReason || this.quickReasons[0]);
  }

  selectPreset(reason: string): void {
    this.reasonText.set(reason);
  }

  onSubmit(): void {
    if (this.isSubmitting) return;
    const reason = this.reasonText().trim();
    if (!reason) return;
    this.confirm.emit(reason);
  }
}

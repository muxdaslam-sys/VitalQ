import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { QueueToken } from '../../models/queue.model';
import { BrandLogoComponent } from '../brand-logo/brand-logo.component';

@Component({
  selector: 'app-token-slip',
  standalone: true,
  imports: [CommonModule, BrandLogoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="printable-slip bg-white border border-slate-300 rounded-2xl p-4 w-full max-w-[340px] mx-auto text-left text-slate-900 shadow-xs space-y-3 font-sans">
      <!-- 1. Official Clinic Header -->
      <div class="flex items-center justify-between gap-2 pb-2.5 border-b border-dashed border-slate-300">
        <div class="flex items-center gap-2 min-w-0">
          <app-brand-logo containerClass="w-8 h-8 rounded-lg" />
          <div class="min-w-0">
            <span class="font-black text-xs uppercase tracking-wider text-slate-900 block leading-tight">VitalQ Clinic</span>
            <span class="text-[10px] font-semibold text-slate-500 block leading-tight">Outpatient Pass</span>
          </div>
        </div>
        <div class="text-right shrink-0">
          <span class="text-[10px] font-bold text-slate-700 font-mono block">{{ token.bookedAtUtc | date:'dd MMM yyyy' }}</span>
          <span class="text-[10px] font-medium text-slate-500 font-mono block">{{ token.bookedAtUtc | date:'shortTime' }}</span>
        </div>
      </div>

      <!-- 2. High-Contrast Token Number & Priority Block -->
      <div class="bg-slate-50 border border-slate-200 rounded-xl py-2.5 px-3 text-center space-y-1.5">
        <span class="text-[10px] font-extrabold uppercase tracking-widest text-slate-400 block">Consultation Token</span>
        <span class="text-3xl font-black text-teal-800 font-mono tracking-tight block leading-none">{{ token.tokenNumber }}</span>
        <div class="flex items-center justify-center gap-1.5 pt-1 flex-wrap">
          <span class="px-2 py-0.5 rounded-full text-[10px] font-bold uppercase tracking-wider border border-slate-300 bg-white text-slate-800">
            {{ token.status }}
          </span>
          @if (isEmergency()) {
            <span class="px-2 py-0.5 rounded-full text-[10px] font-extrabold uppercase tracking-wider bg-rose-100 text-rose-800 border border-rose-300">
              Code Red - Immediate
            </span>
          } @else if (token.triageLevel) {
            <span class="px-2 py-0.5 rounded-full text-[10px] font-bold uppercase tracking-wider border"
                  [ngClass]="{
                    'bg-amber-100 text-amber-800 border-amber-300': token.triageLevel === 'Yellow',
                    'bg-emerald-100 text-emerald-800 border-emerald-300': token.triageLevel === 'Green',
                    'bg-slate-100 text-slate-700 border-slate-300': token.triageLevel !== 'Yellow' && token.triageLevel !== 'Green'
                  }">
              CTAS: {{ token.triageLevel }}
            </span>
          }
        </div>
      </div>

      <!-- 3. Patient & Chamber Routing Table -->
      <div class="space-y-1.5 text-xs">
        <div class="flex items-start justify-between gap-3">
          <span class="text-slate-500 shrink-0">Patient</span>
          <div class="text-right min-w-0">
            <span class="font-bold text-slate-900 block break-words">{{ token.patientName }}</span>
            @if (token.patientPhone) {
              <span class="text-[10px] font-mono text-slate-500 block">{{ token.patientPhone }}</span>
            }
          </div>
        </div>
        <div class="flex items-baseline justify-between gap-3">
          <span class="text-slate-500 shrink-0">Doctor</span>
          <span class="font-bold text-slate-900 text-right">Dr. {{ token.doctorName }}</span>
        </div>
        <div class="flex items-baseline justify-between gap-3">
          <span class="text-slate-500 shrink-0">Department</span>
          <span class="font-semibold text-slate-800 text-right">{{ token.departmentName }}</span>
        </div>
        <div class="flex items-baseline justify-between gap-3">
          <span class="text-slate-500 shrink-0">Chamber</span>
          <span class="font-bold text-slate-900 text-right">Room {{ token.roomNumber || 'TBD' }}</span>
        </div>
        @if (token.nursingStationName || token.locationFloor) {
          <div class="flex items-baseline justify-between gap-3">
            <span class="text-slate-500 shrink-0">Station</span>
            <span class="font-medium text-slate-700 text-right">
              {{ token.nursingStationName || 'Nurse Desk' }}{{ token.locationFloor ? ' (' + token.locationFloor + ')' : '' }}
            </span>
          </div>
        }
      </div>

      <!-- 4. Next-Step Guidance & Wait Info -->
      <div class="bg-teal-50/70 border border-teal-200 rounded-xl p-2.5 text-center space-y-1">
        <p class="text-[11px] font-semibold text-teal-950 leading-snug">
          {{ token.nextStepInstruction || 'Please proceed to the designated station or consultation waiting area.' }}
        </p>
        @if (token.status === 'Waiting') {
          <p class="text-[10px] font-mono font-bold text-teal-800">
            Ahead: {{ token.patientsAhead }} | Est. Wait: ~{{ token.estimatedWaitMinutes }}m
          </p>
        }
      </div>

      <!-- 5. Walk-In Online Tracking Footer -->
      <div class="pt-2 border-t border-dashed border-slate-300 text-center">
        <p class="text-[10px] text-slate-500 leading-tight">
          Track live queue online at <span class="font-mono font-bold text-slate-800">/track</span> using Token <span class="font-mono font-bold text-slate-800">{{ token.tokenNumber }}</span>
        </p>
      </div>
    </div>
  `
})
export class TokenSlipComponent {
  @Input({ required: true }) token!: QueueToken;

  isEmergency(): boolean {
    return this.token.triageLevel === 'Red' || this.token.baseWeight >= 1000;
  }
}

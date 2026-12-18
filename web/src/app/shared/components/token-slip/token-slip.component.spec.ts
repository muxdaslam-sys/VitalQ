import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TokenSlipComponent } from './token-slip.component';
import { QueueToken } from '../../models/queue.model';

describe('TokenSlipComponent', () => {
  const createToken = (overrides: Partial<QueueToken> = {}): QueueToken => ({
    id: 'tok-1',
    tokenNumber: 'CARD-261218-001',
    patientId: 'pat-1',
    patientName: 'Aarav Sharma',
    patientPhone: '9876543210',
    departmentId: 'dept-1',
    departmentName: 'Cardiology',
    departmentCode: 'CARD',
    doctorId: 'doc-1',
    doctorName: 'Meera Nair',
    roomNumber: '104',
    status: 'Booked',
    priorityScore: 100,
    baseWeight: 100,
    patientsAhead: 2,
    estimatedWaitMinutes: 12,
    bookedAtUtc: '2026-12-18T09:30:00Z',
    nursingStationName: 'Station A',
    locationFloor: 'Floor 1',
    nextStepInstruction: 'Report to Station A for vitals.',
    ...overrides
  });

  let fixture: ComponentFixture<TokenSlipComponent>;
  let component: TokenSlipComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TokenSlipComponent]
    }).compileComponents();

    fixture = TestBed.createComponent(TokenSlipComponent);
    component = fixture.componentInstance;
  });

  it('should render official hospital pass details and /track hint', () => {
    component.token = createToken();
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('VitalQ Clinic');
    expect(text).toContain('CARD-261218-001');
    expect(text).toContain('Aarav Sharma');
    expect(text).toContain('Dr. Meera Nair');
    expect(text).toContain('Room 104');
    expect(text).toContain('Station A (Floor 1)');
    expect(text).toContain('/track');
  });

  it('should display Code Red badge for emergency tokens', () => {
    component.token = createToken({
      status: 'Waiting',
      triageLevel: 'Red',
      baseWeight: 1000
    });
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(component.isEmergency()).toBeTrue();
    expect(text).toContain('Code Red - Immediate');
    expect(text).toContain('Ahead: 2');
  });
});

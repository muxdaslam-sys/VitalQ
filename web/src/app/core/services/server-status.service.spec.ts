import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ServerStatusService } from './server-status.service';

describe('ServerStatusService', () => {
  let service: ServerStatusService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [ServerStatusService, provideHttpClient(), provideHttpClientTesting()]
    });
    service = TestBed.inject(ServerStatusService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    service.ngOnDestroy();
    httpMock.verify();
  });

  it('should not show waking overlay for fast requests under 4s', fakeAsync(() => {
    service.beginRequest();
    tick(1000);
    service.endRequest();
    tick(4000);

    expect(service.isServerWaking()).toBeFalse();
  }));

  it('should show waking overlay after 4s and clear once request completes', fakeAsync(() => {
    service.beginRequest();
    tick(4000);
    expect(service.isServerWaking()).toBeTrue();

    service.endRequest();
    expect(service.isServerWaking()).toBeFalse();
  }));

  it('should keep waking overlay active while at least one request is still pending', fakeAsync(() => {
    service.beginRequest();
    service.beginRequest();
    tick(4000);
    expect(service.isServerWaking()).toBeTrue();

    service.endRequest();
    expect(service.isServerWaking()).toBeTrue();

    service.endRequest();
    expect(service.isServerWaking()).toBeFalse();
  }));

  it('should record and clear cold-start errors cleanly', () => {
    service.reportColdStartError('Server waking up');
    expect(service.coldStartError()).toBe('Server waking up');

    service.clearError();
    expect(service.coldStartError()).toBeNull();
  });
});

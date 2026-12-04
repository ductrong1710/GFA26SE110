"""Explicitly unavailable aircraft; no transport or simulated success in production."""

NOT_CONFIGURED = 'AIRCRAFT_CONTROLLER_NOT_CONFIGURED'


class AircraftUnavailable(RuntimeError):
    def __init__(self):
        super().__init__(NOT_CONFIGURED)


class SafetyController:
    def __init__(self, settings):
        self.ground_test = settings.ground_test or settings.dry_run
        self._recovery = False

    @property
    def airborne_possible(self):
        return self._recovery

    def recover(self):
        self._recovery = True

    def prepare(self):
        raise AircraftUnavailable()

    def preflight(self):
        raise AircraftUnavailable()

    def confirm_ground(self):
        # An operator phrase cannot substitute for the missing ground-evidence provider.
        raise AircraftUnavailable()

    def snapshot(self):
        return {'status': NOT_CONFIGURED, 'recoveryRequired': self._recovery}

    def close(self):
        pass

"""Explicit permission stub for sensor transport/storage unit tests only.

Backend policy and production wiring are exercised separately with the real authorizer.
"""


class CollectionPermissionStub:
    def require_node(self, node, mission_id=None):
        pass

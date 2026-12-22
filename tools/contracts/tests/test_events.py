"""Every event type has a closed schema and a worked example."""

import copy
import json
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/contracts"))

from check_fixtures import load_schemas  # noqa: E402

EXAMPLES = ROOT / "contracts/events/examples"
STREAMS = {
    "TransferRecorded": "ledger",
    "TransferReversed": "ledger",
    "TransfersImported": "ledger",
    "RelationshipObserved": "ledger",
    "RelationshipSuperseded": "ledger",
    "ChainSegmentApplied": "chain:1",
    "RiskPolicyActivated": "reference",
    "HubListChanged": "reference",
}


def example(name):
    return json.loads((EXAMPLES / f"{name}.json").read_text(encoding="utf-8"))


class Events(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.envelope = load_schemas()[0]

    def errors(self, event):
        return [e.message for e in self.envelope.iter_errors(event)]

    def test_the_envelope_lists_exactly_the_documented_types(self):
        self.assertEqual(set(self.envelope.schema["properties"]["type"]["enum"]), set(STREAMS))

    def test_each_type_has_a_valid_example_on_its_stream(self):
        for name, stream in STREAMS.items():
            with self.subTest(name):
                event = example(name)
                self.assertEqual((event["type"], event["streamId"]), (name, stream))
                self.assertEqual(self.errors(event), [])

    def test_an_unknown_payload_field_is_rejected(self):
        for name in STREAMS:
            with self.subTest(name):
                event = example(name)
                event["payload"]["extra"] = 1
                self.assertNotEqual(self.errors(event), [])

    def test_a_missing_payload_field_is_rejected(self):
        for name in STREAMS:
            for field in example(name)["payload"]:
                with self.subTest(f"{name}.{field}"):
                    event = example(name)
                    del event["payload"][field]
                    self.assertNotEqual(self.errors(event), [])

    def test_each_type_is_refused_on_another_stream(self):
        for name, stream in STREAMS.items():
            with self.subTest(name):
                event = example(name)
                event["streamId"] = "ledger" if stream != "ledger" else "reference"
                self.assertNotEqual(self.errors(event), [])

    def test_an_import_holds_between_one_and_a_thousand_transfers(self):
        event = example("TransfersImported")
        one = event["payload"]["transfers"][0]
        for count, accepted in ((0, False), (1, True), (1000, True), (1001, False)):
            with self.subTest(count):
                changed = copy.deepcopy(event)
                changed["payload"]["transfers"] = [one] * count
                self.assertEqual(self.errors(changed) == [], accepted)


if __name__ == "__main__":
    unittest.main()

"""The public API description is valid OpenAPI 3.1 and keeps the house rules."""

import copy
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/contracts"))

OPERATIONS = {
    ("post", "/api/v1/entities"),
    ("post", "/api/v1/accounts"),
    ("post", "/api/v1/relationships"),
    ("post", "/api/v1/transfers"),
    ("post", "/api/v1/transfers/batch"),
    ("post", "/api/v1/transfers/{transferId}/reversals"),
    ("get", "/api/v1/transfers/{transferId}"),
    ("get", "/api/v1/receipts/{receiptId}"),
    ("get", "/api/v1/graph/neighborhood"),
    ("get", "/api/v1/graph/paths"),
    ("get", "/api/v1/graph/status"),
    ("get", "/health/live"),
    ("get", "/health/ready"),
    ("get", "/auth/login"),
    ("get", "/signin-oidc"),
    ("post", "/auth/logout"),
    ("get", "/api/v1/session"),
}


class OpenApi(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import check_openapi

        cls.check = check_openapi
        cls.spec = check_openapi.load()

    def problems_after(self, change):
        spec = copy.deepcopy(self.spec)
        change(spec)
        return "\n".join(self.check.problems(spec))

    def test_openapi_is_valid_and_follows_the_rules(self):
        self.assertEqual(self.check.problems(self.spec), [])

    def test_the_documented_operations_and_no_others_exist(self):
        found = {(method, path) for path, item in self.spec["paths"].items()
                 for method in item if method in ("get", "post", "put", "patch", "delete")}
        self.assertEqual(found, OPERATIONS)

    def test_one_bad_item_does_not_fail_the_whole_import(self):
        from jsonschema import Draft202012Validator

        schemas = self.spec["components"]["schemas"]
        validator = Draft202012Validator({**schemas["TransferBatch"], "components": {"schemas": schemas}})
        self.assertTrue(validator.is_valid({"items": [{"amountBaseUnits": 5}]}))
        for body in ({"items": []}, {"items": [{}] * 1001}, {"items": ["not an object"]}, {"other": 1}):
            with self.subTest(str(body)[:40]):
                self.assertFalse(validator.is_valid(body))

    def test_a_structural_error_is_reported(self):
        self.assertIn("info", self.problems_after(lambda s: s.pop("info")))

    def test_a_post_without_an_idempotency_key_is_reported(self):
        def change(spec):
            spec["paths"]["/api/v1/entities"]["post"]["parameters"] = []

        self.assertIn("Idempotency-Key", self.problems_after(change))

    def test_an_error_that_is_not_problem_details_is_reported(self):
        def change(spec):
            spec["components"]["responses"]["NotFound"]["content"] = {"application/json": {"schema": {"type": "string"}}}

        self.assertIn("problem+json", self.problems_after(change))

    def test_an_operation_without_authentication_errors_is_reported(self):
        def change(spec):
            del spec["paths"]["/api/v1/graph/status"]["get"]["responses"]["401"]

        self.assertIn("401", self.problems_after(change))

    def test_only_health_and_sign_in_may_be_anonymous(self):
        def change(spec):
            spec["paths"]["/api/v1/graph/status"]["get"]["security"] = []

        self.assertIn("anonymous", self.problems_after(change))

    def test_a_health_endpoint_that_asks_for_a_token_is_reported(self):
        def change(spec):
            del spec["paths"]["/health/live"]["get"]["security"]

        self.assertIn("/health/live", self.problems_after(change))

    def test_a_session_operation_that_takes_a_token_is_reported(self):
        def change(spec):
            del spec["paths"]["/api/v1/session"]["get"]["security"]

        self.assertIn("/api/v1/session", self.problems_after(change))

    def test_signing_out_without_the_antiforgery_answer_is_reported(self):
        def change(spec):
            del spec["paths"]["/auth/logout"]["post"]["responses"]["403"]

        self.assertIn("403", self.problems_after(change))

    def test_an_amount_that_differs_from_the_event_contract_is_reported(self):
        def change(spec):
            spec["components"]["schemas"]["Amount"]["pattern"] = "^[0-9]+$"

        self.assertIn("Amount", self.problems_after(change))

    def test_an_open_request_body_is_reported(self):
        def change(spec):
            del spec["components"]["schemas"]["TransferCreate"]["additionalProperties"]

        self.assertIn("TransferCreate", self.problems_after(change))


if __name__ == "__main__":
    unittest.main()

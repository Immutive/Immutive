// 形式 1 は All に対する位置照合とキー照合を同じ JSON で保存した。
internal static class Legacy
{
    internal const string Scalar = """
        {
          "format": "StructuralView.Selection",
          "version": 1,
          "viewId": "orders",
          "selection": {
            "version": 1,
            "selections": [
              {
                "reference": {
                  "catalogId": {
                    "value": "orders"
                  },
                  "fieldId": {
                    "value": "auto:m:Shipping"
                  }
                },
                "elementSelectors": []
              }
            ]
          }
        }
        """;
    internal const string Definition = """
        {
          "format": "StructuralView.Definition",
          "version": 1,
          "structure": {
            "version": 1,
            "root": {
              "value": "orders"
            },
            "sources": [
              {
                "id": {
                  "value": "orders"
                },
                "parent": null,
                "nodes": [
                  {
                    "kind": 0,
                    "valueTypeId": null,
                    "keyTypeId": null,
                    "children": [
                      {
                        "segment": "m:Lines",
                        "fixedId": null,
                        "target": 1
                      },
                      {
                        "segment": "m:Shipping",
                        "fixedId": null,
                        "target": 2
                      }
                    ],
                    "arrayRank": null
                  },
                  {
                    "kind": 2,
                    "valueTypeId": null,
                    "keyTypeId": "Int32",
                    "children": [
                      {
                        "segment": "e",
                        "fixedId": null,
                        "target": 3
                      }
                    ],
                    "arrayRank": null
                  },
                  {
                    "kind": null,
                    "valueTypeId": "Int32",
                    "keyTypeId": null,
                    "children": [],
                    "arrayRank": null
                  },
                  {
                    "kind": 0,
                    "valueTypeId": null,
                    "keyTypeId": null,
                    "children": [
                      {
                        "segment": "m:Price",
                        "fixedId": null,
                        "target": 4
                      }
                    ],
                    "arrayRank": null
                  },
                  {
                    "kind": null,
                    "valueTypeId": "Int32",
                    "keyTypeId": null,
                    "children": [],
                    "arrayRank": null
                  }
                ]
              }
            ],
            "contracts": []
          },
          "semantics": []
        }
        """;
    internal const string Key = """
        {
          "format": "StructuralView.Selection",
          "version": 1,
          "viewId": "orders",
          "selection": {
            "version": 1,
            "selections": [
              {
                "reference": {
                  "catalogId": {
                    "value": "orders"
                  },
                  "fieldId": {
                    "value": "auto:m:Lines/e/m:Price"
                  }
                },
                "elementSelectors": [
                  {
                    "scope": {
                      "catalogId": {
                        "value": "orders"
                      },
                      "fieldId": {
                        "value": "auto:m:Lines"
                      }
                    },
                    "kind": 3,
                    "index": null,
                    "key": {
                      "codecId": "int32",
                      "version": 1,
                      "payload": "7"
                    }
                  }
                ]
              }
            ]
          }
        }
        """;
    internal const string All = """
        {
          "format": "StructuralView.Selection",
          "version": 1,
          "viewId": "orders",
          "selection": {
            "version": 1,
            "selections": [
              {
                "reference": {
                  "catalogId": {
                    "value": "orders"
                  },
                  "fieldId": {
                    "value": "auto:m:Lines/e/m:Price"
                  }
                },
                "elementSelectors": [
                  {
                    "scope": {
                      "catalogId": {
                        "value": "orders"
                      },
                      "fieldId": {
                        "value": "auto:m:Lines"
                      }
                    },
                    "kind": 1,
                    "index": null,
                    "key": null
                  }
                ]
              }
            ]
          }
        }
        """;
    internal const string Index = """
        {
          "format": "StructuralView.Selection",
          "version": 1,
          "viewId": "orders",
          "selection": {
            "version": 1,
            "selections": [
              {
                "reference": {
                  "catalogId": {
                    "value": "orders"
                  },
                  "fieldId": {
                    "value": "auto:m:Lines/e/m:Price"
                  }
                },
                "elementSelectors": [
                  {
                    "scope": {
                      "catalogId": {
                        "value": "orders"
                      },
                      "fieldId": {
                        "value": "auto:m:Lines"
                      }
                    },
                    "kind": 2,
                    "index": 1,
                    "key": null
                  }
                ]
              }
            ]
          }
        }
        """;
}

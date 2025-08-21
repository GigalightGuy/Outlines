using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Outlines {
    public class SmoothNormals : AssetPostprocessor {

        void OnPostprocessModel(GameObject gameObject) {
            if (gameObject.TryGetComponent(out MeshFilter meshFilter)) {
                Debug.Log("Baking smooth normals");
                Mesh mesh = meshFilter.sharedMesh;
                BakeSmoothNormals(mesh);
            }
        }

        void BakeSmoothNormals(Mesh mesh) {
            float epsilon = 1e-6f;

            List<Vector3> positions = new();
            List<Vector3> normals   = new();

            mesh.GetVertices(positions);
            mesh.GetNormals(normals);

            List<Vector3> smoothNormals = new(normals);

            HashSet<int> mergedIndices = new();

            List<int>     overlapIndices = new();
            List<Vector3> overlapNormals = new();

            for (int i = 0; i < positions.Count; i++) {
                overlapIndices.Clear();
                overlapNormals.Clear();
                    
                for (int j = i + 1; j < positions.Count; j++) {
                    if (Vector3.SqrMagnitude(positions[i] - positions[j]) < epsilon*epsilon &&
                        !mergedIndices.Contains(j)) {

                        mergedIndices.Add(j);
                        overlapIndices.Add(j);
                        overlapNormals.Add(normals[j]);
                    }
                }

                if (overlapIndices.Count > 0) {
                    Vector3 acc = normals[i];
                    for (int j = 0; j < overlapNormals.Count; j++) {
                        acc += overlapNormals[j];
                    }
                    Vector3 smoothNormal = Vector3.Normalize(acc);

                    smoothNormals[i] = smoothNormal;
                    for (int j = 0; j < overlapIndices.Count; j++) {
                        smoothNormals[overlapIndices[j]] = smoothNormal;
                    }
                }
            }

            mesh.SetUVs(2, smoothNormals);
        }
    }
}

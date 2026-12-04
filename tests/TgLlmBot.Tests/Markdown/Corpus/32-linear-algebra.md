# Matrix Multiplication and Determinants

## Matrix Multiplication

Matrix multiplication combines two matrices to produce a third matrix. Given an $m \times n$ matrix $A$ and an $n \times p$ matrix $B$, their product $C = AB$ is an $m \times p$ matrix where each entry is computed as:

$$c_{ij} = \sum_{k=1}^{n} a_{ik} b_{kj}$$

This means the element $c_{ij}$ is the **dot product** of row $i$ from $A$ and column $j$ from $B$.

### Example

Let:

$$A = \begin{pmatrix} 1 & 2 & 3 \\ 4 & 5 & 6 \end{pmatrix}, \quad B = \begin{pmatrix} 7 & 8 \\ 9 & 10 \\ 11 & 12 \end{pmatrix}$$

$A$ is $2 \times 3$ and $B$ is $3 \times 2$, so $C = AB$ will be $2 \times 2$.

**Computing each entry:**

$$c_{11} = a_{11}b_{11} + a_{12}b_{21} + a_{13}b_{31} = (1)(7) + (2)(9) + (3)(11) = 7 + 18 + 33 = 58$$

$$c_{12} = a_{11}b_{12} + a_{12}b_{22} + a_{13}b_{32} = (1)(8) + (2)(10) + (3)(12) = 8 + 20 + 36 = 64$$

$$c_{21} = a_{21}b_{11} + a_{22}b_{21} + a_{23}b_{31} = (4)(7) + (5)(9) + (6)(11) = 28 + 45 + 66 = 139$$

$$c_{22} = a_{21}b_{12} + a_{22}b_{22} + a_{23}b_{32} = (4)(8) + (5)(10) + (6)(12) = 32 + 50 + 72 = 154$$

Therefore:

$$C = AB = \begin{pmatrix} 58 & 64 \\ 139 & 154 \end{pmatrix}$$

> ⚠️ **Important:** Matrix multiplication is **not** commutative — in general $AB \neq BA$.

---

## Determinants

The determinant is a scalar value associated with a **square** matrix. It encodes properties like invertibility and area/volume scaling.

### 2×2 Determinant

For a matrix:

$$A = \begin{pmatrix} a_{11} & a_{12} \\ a_{21} & a_{22} \end{pmatrix}$$

The determinant is:

$$\det(A) = |A| = a_{11}a_{22} - a_{12}a_{21}$$

**Example:**

$$A = \begin{pmatrix} 3 & 4 \\ 2 & 5 \end{pmatrix}$$

$$\det(A) = (3)(5) - (4)(2) = 15 - 8 = 7$$

---

### 3×3 Determinant (Cofactor Expansion)

For a $3 \times 3$ matrix:

$$A = \begin{pmatrix} a_{11} & a_{12} & a_{13} \\ a_{21} & a_{22} & a_{23} \\ a_{31} & a_{32} & a_{33} \end{pmatrix}$$

We expand along the first row using **minors** and **cofactors**:

$$\det(A) = a_{11}C_{11} + a_{12}C_{12} + a_{13}C_{13}$$

where each cofactor is $C_{ij} = (-1)^{i+j} M_{ij}$, and $M_{ij}$ is the **minor** (the determinant of the $2 \times 2$ matrix left after removing row $i$ and column $j$).

**Example:**

$$A = \begin{pmatrix} 1 & 2 & 3 \\ 4 & 5 & 6 \\ 7 & 8 & 10 \end{pmatrix}$$

**Step 1:** Compute each minor.

$$M_{11} = \det\begin{pmatrix} 5 & 6 \\ 8 & 10 \end{pmatrix} = (5)(10) - (6)(8) = 50 - 48 = 2$$

$$M_{12} = \det\begin{pmatrix} 4 & 6 \\ 7 & 10 \end{pmatrix} = (4)(10) - (6)(7) = 40 - 42 = -2$$

$$M_{13} = \det\begin{pmatrix} 4 & 5 \\ 7 & 8 \end{pmatrix} = (4)(8) - (5)(7) = 32 - 35 = -3$$

**Step 2:** Apply cofactor signs and compute:

$$\det(A) = (+1)(1)(2) + (-1)(2)(-2) + (+1)(3)(-3)$$

$$\det(A) = 2 + 4 - 9 = -3$$

---

## Key Properties

| Property | Formula |
|----------|---------|
| Product rule | $\det(AB) = \det(A) \cdot \det(B)$ |
| Scalar multiplication ($n \times n$) | $\det(kA) = k^n \det(A)$ |
| Transpose | $\det(A^T) = \det(A)$ |
| Invertibility | $A^{-1}$ exists $\iff \det(A) \neq 0$ |
| Identity matrix | $\det(I) = 1$ |

---

## Connecting the Two: Inverse via Determinant

For a $2 \times 2$ matrix, the inverse is:

$$A^{-1} = \frac{1}{\det(A)} \begin{pmatrix} a_{22} & -a_{12} \\ -a_{21} & a_{11} \end{pmatrix}$$

This shows how the determinant directly controls whether a matrix can be inverted — if $\det(A) = 0$, the matrix is **singular** and has no inverse.
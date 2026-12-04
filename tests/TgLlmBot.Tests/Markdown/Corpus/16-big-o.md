# Big-O Notation: A Comprehensive Guide

## What is Big-O?

Big-O notation describes the **upper bound** of an algorithm's time or space complexity — how the runtime grows as the input size $n$ increases. It tells us the *worst-case* scenario, abstracting away constants and lower-order terms.

> **Formal Definition:**  
> $f(n) = O(g(n))$ if and only if there exist positive constants $c$ and $n_0$ such that:
> $$0 \leq f(n) \leq c \cdot g(n) \quad \forall \, n \geq n_0$$

---

## Common Complexities Compared

| Complexity | Name | Formula | Example Algorithm | $n = 10$ | $n = 100$ | $n = 1000$ |
|:----------:|:----:|:-------:|:-----------------:|:--------:|:---------:|:----------:|
| $O(1)$ | Constant | $T(n) = c$ | Array index access | 1 | 1 | 1 |
| $O(\log n)$ | Logarithmic | $T(n) = c \cdot \log_2 n$ | Binary search | ~3 | ~7 | ~10 |
| $O(n \log n)$ | Linearithmic | $T(n) = c \cdot n \log_2 n$ | Merge sort, Heapsort | ~33 | ~664 | ~9,966 |
| $O(n)$ | Linear | $T(n) = c \cdot n$ | Linear search | 10 | 100 | 1,000 |
| $O(n^2)$ | Quadratic | $T(n) = c \cdot n^2$ | Bubble sort, Insertion sort | 100 | 10,000 | 1,000,000 |
| $O(n^3)$ | Cubic | $T(n) = c \cdot n^3$ | Naive matrix multiplication | 1,000 | 1,000,000 | $10^9$ |
| $O(2^n)$ | Exponential | $T(n) = c \cdot 2^n$ | Recursive Fibonacci (naive) | 1,024 | $1.27 \times 10^{30}$ | Infeasible |
| $O(n!)$ | Factorial | $T(n) = c \cdot n!$ | Traveling salesman (brute force) | 3,628,800 | Infeasible | Infeasible |

---

## Key Formulas in Detail

### 1. Constant — $O(1)$
$$T(n) = \Theta(1)$$
The runtime is **independent** of input size.

---

### 2. Logarithmic — $O(\log n)$
$$T(n) = \Theta(\log_b n)$$
Each step reduces the problem by a constant factor. Common in **divide-and-conquer on sorted data**.

> Note: The base of the logarithm doesn't matter in Big-O since $\log_a n = \frac{\log_b n}{\log_b a}$, and $\frac{1}{\log_b a}$ is a constant.

---

### 3. Linearithmic — $O(n \log n)$
$$T(n) = \Theta(n \log n)$$
Appears in efficient comparison-based sorting algorithms. Recurrence relation:
$$T(n) = 2\,T\!\left(\frac{n}{2}\right) + O(n)$$

---

### 4. Quadratic — $O(n^2)$
$$T(n) = \Theta(n^2)$$
Typically arises from **nested loops** over the same input:
```python
for i in range(n):
    for j in range(n):
        # work
```

---

### 5. Exponential — $O(2^n)$
$$T(n) = \Theta(2^n)$$
Common in problems with **overlapping subproblems solved without memoization**:
$$T(n) = T(n-1) + T(n-2)$$

---

## Visual Growth Comparison

```
Ops (log scale)
│
│                              O(n!)
│                             ╱
│                    O(2ⁿ) ╱
│                   ╱    ╱
│             O(n³)   ╱
│            ╱  O(n²)╱
│          ╱   ╱  O(n log n)
│        ╱  O(n)  ╱
│      ╱    ╱  O(n log n)
│    ╱ O(log n)
│──╱──────────────── O(1)
└────────────────────────────── n
```

---

## Practical Rules of Thumb

| Rule | Example |
|------|---------|
| Drop constants | $O(3n) \rightarrow O(n)$ |
| Drop lower-order terms | $O(n^2 + n) \rightarrow O(n^2)$ |
| Different inputs → use the largest | $O(a + b) \rightarrow O(\max(a, b))$ |
| Nested loops multiply | $O(n) \times O(n) = O(n^2)$ |

---

## When Does It Matter?

| Input Size | Practical Impact |
|:----------:|:----------------|
| $n \leq 50$ | $O(n^2)$ is fine — simplicity may win |
| $n \approx 1{,}000$ | $O(n \log n)$ vs $O(n^2)$ becomes noticeable |
| $n \geq 100{,}000$ | Only $O(n \log n)$ or $O(n)$ is viable |
| $n \geq 10^6$ | $O(n^2)$ is **unusable** in practice |

---

## Summary

> **The hierarchy of complexity (from fastest to slowest growth):**
> $$O(1) \subset O(\log n) \subset O(n) \subset O(n \log n) \subset O(n^2) \subset O(n^3) \subset O(2^n) \subset O(n!)$$

Big-O is a tool for **reasoning about scalability**, not for micro-benchmarking. The best algorithm depends on both the growth rate *and* the constant factors relevant to your actual input sizes.
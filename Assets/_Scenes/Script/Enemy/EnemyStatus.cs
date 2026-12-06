using System;
using UnityEngine;

public enum ElementRelation
{
    Neutral,
    SameElement,
    Weakness
}

public class EnemyStatus : MonoBehaviour
{
    [Header("Dữ liệu")]
    [SerializeField] private EnemyData data;

    public static Action<EnemyStatus> enemyDie;
    public static Action<EnemyData> goldplus;

    [Header("Máu")]
    [SerializeField] private float hp;
    private float maxHp;
    private float waveHpMultiplier = 1f;

    [Header("Thanh máu")]
    [SerializeField] private Transform healthbar;
    private Vector3 healthBarOriginalScale;

    [Header("Di chuyển")]
    public float currentSpeed;

    private bool isDead;

    public bool IsAlive => !isDead && hp > 0f && isActiveAndEnabled;

    // Slow theo phần trăm.
    private const float MaxSlowPercent = 0.4f;
    private float activeSlowPercent;
    private float slowExpiresAt;

    // Burn.
    private bool isBurning;

    private double burnExpiresAt;
    private double nextBurnTickAt;

    private float burnTickInterval = 1f;
    private float burnDamage;

    // Sai số nhỏ khi so sánh mốc thời gian.
    private const double BurnTimeEpsilon = 0.000001;

    // Combo nguyên tố
    [Header("Combo nguyên tố")]
    [SerializeField] private float comboWindow = 3f;
    private bool hasLastElement;
    private ElementType lastElement;
    private float comboTimer;
    private float vulnerabilityMultiplier = 1f;
    private float vulnerabilityTimer;

    private void Awake()
    {
        if (healthbar != null)
        {
            healthBarOriginalScale = healthbar.localScale;
        }
    }

    private void OnEnable()
    {
        if (data == null)
        {
            Debug.LogError("Enemy chưa được gán EnemyData.", this);
            gameObject.SetActive(false);
            return;
        }

        float diffHpMult = GetDifficultyHpMultiplier();

        maxHp = Mathf.Max(
            1f,
            Mathf.Ceil(data.Hp * waveHpMultiplier * diffHpMult)
        );

        hp = maxHp;
        isDead = false;

        activeSlowPercent = 0f;
        slowExpiresAt = 0f;

        ResetBurn();
        ResetComboState();

        RecalculateCurrentSpeed();
        UpdateHealthBar();
    }

    private void Update()
    {
        if (!IsAlive || Time.deltaTime <= 0f)
            return;

        UpdateComboTimers(Time.deltaTime);
        UpdateSlow();
        UpdateBurn();
    }

    private void OnDisable()
    {
        ResetBurn();
        ResetComboState();

        activeSlowPercent = 0f;
        slowExpiresAt = 0f;

        if (data != null)
        {
            currentSpeed = data.Speed * GetDifficultySpeedMultiplier();
        }
    }

    // Wave 1–10: HP cơ bản.
    // Từ Wave 11: mỗi Wave tăng thêm 3% HP cơ bản theo code hiện tại.
    public void PrepareForWave(int waveNumber)
    {
        waveHpMultiplier =
            1f + Mathf.Max(0, waveNumber - 10) * 0.03f;
    }

    public void TakeDame(float dame)
    {
        if (!IsAlive || dame <= 0f)
            return;

        float finalDamage = dame * vulnerabilityMultiplier;
        hp = Mathf.Max(0f, hp - finalDamage);
        UpdateHealthBar();

        if (hp <= 0f)
        {
            Die();
        }
    }

    // Gọi hàm này từ đạn/tháp có nguyên tố
    public void ReceiveElementalHit(float rawDamage, ElementType element)
    {
        if (!IsAlive || rawDamage <= 0f)
            return;

        GameDifficulty diff = GetCurrentDifficulty();
        ElementRelation relation = EvaluateElementRelation(element);
        float relationDmgMult = GetRelationDamageMultiplier(relation, diff);
        float relationDurMult = GetRelationEffectDurationMultiplier(relation, diff);

        float totalDamage = rawDamage * relationDmgMult;

        if (diff == GameDifficulty.Easy)
        {
            // Easy: tắt combo, hiệu ứng nhẹ (0.7x)
            ApplyBaseElementEffect(element, rawDamage, 0.7f * relationDurMult);
            TakeDame(totalDamage);
            return;
        }

        if (diff == GameDifficulty.Medium)
        {
            // Medium: combo cơ bản (+15% sát thương khi nối 2 hệ khác nhau)
            if (TryConsumeDifferentElement(element))
            {
                totalDamage += rawDamage * 0.15f;
            }

            ApplyBaseElementEffect(element, rawDamage, 1f * relationDurMult);
            TakeDame(totalDamage);
            return;
        }

        // Hard: bật combo nguyên tố + khắc hệ
        if (TryConsumeDifferentElement(element))
        {
            totalDamage += TriggerHardCombo(lastElement, element, rawDamage);
        }

        ApplyBaseElementEffect(element, rawDamage, 1f * relationDurMult);
        TakeDame(totalDamage);
    }

    private bool TryConsumeDifferentElement(ElementType currentElement)
    {
        if (hasLastElement && lastElement != currentElement)
        {
            hasLastElement = false;
            comboTimer = 0f;
            return true;
        }

        lastElement = currentElement;
        hasLastElement = true;
        comboTimer = comboWindow;
        return false;
    }

    private float TriggerHardCombo(ElementType first, ElementType second, float baseHitDamage)
    {
        bool IsPair(ElementType a, ElementType b) =>
            (first == a && second == b) || (first == b && second == a);

        // 1. Fire + Explosive: Nổ lan sát thương phụ
        if (IsPair(ElementType.Fire, ElementType.Explosive))
        {
            DealSplashDamage(baseHitDamage * 0.6f, 2.5f);
            return baseHitDamage * 0.25f;
        }

        // 2. Ice + Strong: Làm chậm sâu + tăng sát thương nhận vào
        if (IsPair(ElementType.Ice, ElementType.Strong))
        {
            ApplySlowEffect(MaxSlowPercent, 2.0f);
            vulnerabilityMultiplier = Mathf.Max(vulnerabilityMultiplier, 1.25f);
            vulnerabilityTimer = Mathf.Max(vulnerabilityTimer, 3.0f);
            return baseHitDamage * 0.15f;
        }

        // 3. Ice + Fire: Xóa hiệu ứng làm chậm hiện tại và gây sát thương sốc nhẹ
        if (IsPair(ElementType.Ice, ElementType.Fire))
        {
            ClearSlowEffect();
            return baseHitDamage * 0.1f;
        }

        return baseHitDamage * 0.1f;
    }

    private void ApplyBaseElementEffect(ElementType element, float baseDamage, float effectMult)
    {
        switch (element)
        {
            case ElementType.Ice:
                ApplySlowEffect(0.25f * effectMult, 1.5f);
                break;

            case ElementType.Fire:
                ApplyBurn(Mathf.Max(3f, 5f * effectMult), 1.5f, 1f);
                break;

            case ElementType.Explosive:
                DealSplashDamage(Mathf.Max(2f, baseDamage * 0.25f * effectMult), 1.5f);
                break;
        }
    }

    private ElementRelation EvaluateElementRelation(ElementType towerElement)
    {
        if (data == null || data.enemyElement == EnemyElement.Neutral)
            return ElementRelation.Neutral;

        // Quái Nhanh (Fast): khắc hệ là Ice, kháng/tương đồng là Fast
        if (data.enemyElement == EnemyElement.Fast)
        {
            if (towerElement == ElementType.Fast)
                return ElementRelation.SameElement;

            if (towerElement == ElementType.Ice)
                return ElementRelation.Weakness;

            return ElementRelation.Neutral;
        }

        // Quái Trâu (Armor): khắc hệ là Strong, kháng/tương đồng là Explosive
        if (data.enemyElement == EnemyElement.Armor)
        {
            if (towerElement == ElementType.Explosive)
                return ElementRelation.SameElement;

            if (towerElement == ElementType.Strong)
                return ElementRelation.Weakness;

            return ElementRelation.Neutral;
        }

        return ElementRelation.Neutral;
    }

    private float GetRelationDamageMultiplier(ElementRelation relation, GameDifficulty diff)
    {
        if (relation == ElementRelation.SameElement)
        {
            if (diff == GameDifficulty.Hard) return 0.5f;
            if (diff == GameDifficulty.Medium) return 0.75f;
        }

        return 1.0f;
    }

    private float GetRelationEffectDurationMultiplier(ElementRelation relation, GameDifficulty diff)
    {
        if (relation == ElementRelation.Weakness)
        {
            if (diff == GameDifficulty.Hard) return 1.6f;
            if (diff == GameDifficulty.Medium) return 1.3f;
        }

        return 1.0f;
    }

    private void DealSplashDamage(float splashDamage, float radius)
    {
        if (splashDamage <= 0f || radius <= 0f)
            return;

        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, radius);
        foreach (Collider2D col in hits)
        {
            if (col.gameObject == gameObject)
                continue;

            EnemyStatus other = col.GetComponent<EnemyStatus>();
            if (other != null && other.IsAlive)
            {
                other.TakeDame(splashDamage);
            }
        }
    }

    private void UpdateComboTimers(float dt)
    {
        if (hasLastElement && comboTimer > 0f)
        {
            comboTimer -= dt;
            if (comboTimer <= 0f)
            {
                hasLastElement = false;
                comboTimer = 0f;
            }
        }

        if (vulnerabilityTimer > 0f)
        {
            vulnerabilityTimer -= dt;
            if (vulnerabilityTimer <= 0f)
            {
                vulnerabilityMultiplier = 1f;
                vulnerabilityTimer = 0f;
            }
        }
    }

    private void ResetComboState()
    {
        hasLastElement = false;
        comboTimer = 0f;
        vulnerabilityMultiplier = 1f;
        vulnerabilityTimer = 0f;
    }

    private void Die()
    {
        if (isDead)
            return;

        isDead = true;

        goldplus?.Invoke(data);
        enemyDie?.Invoke(this);

        gameObject.SetActive(false);
    }

    protected void UpdateHealthBar()
    {
        if (healthbar == null || maxHp <= 0f)
            return;

        float healthBarPercent = Mathf.Clamp01(hp / maxHp);

        Vector3 scale = healthBarOriginalScale;
        scale.x = healthBarOriginalScale.x * healthBarPercent;

        healthbar.localScale = scale;
    }

    // ================= SLOW =================

    public void ApplySlowEffect(float slowPercent, float duration)
    {
        if (!IsAlive || duration <= 0f)
            return;

        slowPercent = Mathf.Clamp(
            slowPercent,
            0f,
            MaxSlowPercent
        );

        if (slowPercent <= 0f)
            return;

        if (Time.time >= slowExpiresAt)
        {
            activeSlowPercent = 0f;
        }

        activeSlowPercent = Mathf.Max(
            activeSlowPercent,
            slowPercent
        );

        slowExpiresAt = Mathf.Max(
            slowExpiresAt,
            Time.time + duration
        );

        RecalculateCurrentSpeed();
    }

    private void ClearSlowEffect()
    {
        activeSlowPercent = 0f;
        slowExpiresAt = 0f;
        RecalculateCurrentSpeed();
    }

    private void UpdateSlow()
    {
        if (activeSlowPercent <= 0f)
            return;

        if (Time.time >= slowExpiresAt)
        {
            activeSlowPercent = 0f;
            slowExpiresAt = 0f;

            RecalculateCurrentSpeed();
        }
    }

    private void RecalculateCurrentSpeed()
    {
        if (data == null)
            return;

        currentSpeed = data.Speed * GetDifficultySpeedMultiplier() * (1f - activeSlowPercent);
    }

    // ================= BURN =================

    public void ApplyBurn(
        float damage,
        float duration,
        float tickInterval = 1f)
    {
        if (!IsAlive || damage <= 0f || duration <= 0f)
            return;

        UpdateBurn();

        if (!IsAlive)
            return;

        double now = Time.timeAsDouble;

        if (!isBurning)
        {
            isBurning = true;

            burnDamage = damage;
            burnTickInterval = Mathf.Max(0.1f, tickInterval);

            nextBurnTickAt = now + burnTickInterval;
            burnExpiresAt = now + duration;
        }
        else
        {
            burnDamage = Mathf.Max(burnDamage, damage);

            burnExpiresAt = Math.Max(
                burnExpiresAt,
                now + duration
            );
        }
    }

    private void UpdateBurn()
    {
        if (!isBurning || !IsAlive)
            return;

        double now = Time.timeAsDouble;

        while (
            isBurning &&
            IsAlive &&
            nextBurnTickAt <= now + BurnTimeEpsilon &&
            nextBurnTickAt <= burnExpiresAt + BurnTimeEpsilon)
        {
            float damageThisTick = burnDamage;

            nextBurnTickAt += burnTickInterval;

            TakeDame(damageThisTick);
        }

        if (isBurning && now >= burnExpiresAt)
        {
            ResetBurn();
        }
    }

    private void ResetBurn()
    {
        isBurning = false;

        burnDamage = 0f;
        burnTickInterval = 1f;

        nextBurnTickAt = 0d;
        burnExpiresAt = 0d;
    }

    // ================= ĐỘ KHÓ =================

    private GameDifficulty GetCurrentDifficulty()
    {
        if (DifficultyManager.Instance != null)
        {
            return DifficultyManager.Instance.CurrentDifficulty;
        }

        return GameDifficulty.Medium;
    }

    private float GetDifficultyHpMultiplier()
    {
        if (DifficultyManager.Instance != null)
        {
            return DifficultyManager.Instance.GetHpMultiplier();
        }

        switch (GetCurrentDifficulty())
        {
            case GameDifficulty.Easy: return 0.7f;
            case GameDifficulty.Hard: return 1.5f;
            default: return 1.0f;
        }
    }

    private float GetDifficultySpeedMultiplier()
    {
        if (DifficultyManager.Instance != null)
        {
            return DifficultyManager.Instance.GetSpeedMultiplier();
        }

        switch (GetCurrentDifficulty())
        {
            case GameDifficulty.Easy: return 0.85f;
            case GameDifficulty.Hard: return 1.3f;
            default: return 1.0f;
        }
    }
}
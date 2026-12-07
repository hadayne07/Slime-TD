using UnityEngine;

public class BulletFire : Bullet
{
    public override void OnTriggerEnter2D(Collider2D collision)
    {
        if (!TryConsumeHit(collision, out EnemyStatus targetEnemy))
            return;

        targetEnemy.TakeDame(towerShoot.currentDame, AttackerType);

        if (targetEnemy.IsAlive)
        {
            targetEnemy.ApplyBurn(towerShoot.currentDamageEffect, towerShoot.currentTimeEffect, 1f, AttackerType);
        }

        gameObject.SetActive(false);
    }
}

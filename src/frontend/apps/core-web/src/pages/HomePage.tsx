import { Card, Descriptions, Typography } from 'antd';
import { useGetSystemInfo } from '@medix/api-client';
import { useAuth } from '../auth/AuthContext';

export function HomePage() {
  const { user } = useAuth();
  const systemInfo = useGetSystemInfo();
  const info = systemInfo.data?.status === 200 ? systemInfo.data.data : undefined;

  return (
    <Card>
      <Typography.Title level={3} style={{ marginTop: 0 }}>
        أهلًا {user?.fullName}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        ده هيكل Medix Core الأول. شاشات الأصناف والمشتريات والبيع جاية في السبرينتات الجاية.
      </Typography.Paragraph>
      <Descriptions column={1} bordered size="small" style={{ maxWidth: 480 }}>
        <Descriptions.Item label="الصيدلية">{user?.tenantName}</Descriptions.Item>
        <Descriptions.Item label="كود الصيدلية">{user?.tenantCode}</Descriptions.Item>
        <Descriptions.Item label="المستخدم">{user?.userName}</Descriptions.Item>
        <Descriptions.Item label="وضع التشغيل">{info?.mode ?? '—'}</Descriptions.Item>
        <Descriptions.Item label="الإصدار">{info?.version ?? '—'}</Descriptions.Item>
      </Descriptions>
    </Card>
  );
}

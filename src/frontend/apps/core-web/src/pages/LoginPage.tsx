import { useState } from 'react';
import { useLocation, useNavigate } from 'react-router';
import { Alert, Button, Card, Flex, Form, Input, Typography } from 'antd';
import { LockOutlined, ShopOutlined, UserOutlined } from '@ant-design/icons';
import { ApiError, useGetSystemInfo, type LoginRequest } from '@medix/api-client';
import { colors } from '@medix/ui';
import { useAuth } from '../auth/AuthContext';

const LAST_TENANT_KEY = 'medix.lastTenantCode';

export function LoginPage() {
  const { signIn } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  // On an Edge node the pharmacy is fixed, so the pharmacy code field is hidden.
  const systemInfo = useGetSystemInfo();
  const isEdge = systemInfo.data?.status === 200 && systemInfo.data.data.mode === 'Edge';

  const onFinish = async (values: LoginRequest) => {
    setError(null);
    setSubmitting(true);
    try {
      await signIn({ ...values, tenantCode: isEdge ? null : values.tenantCode });
      if (values.tenantCode) {
        localStorage.setItem(LAST_TENANT_KEY, values.tenantCode);
      }
      const from = (location.state as { from?: string } | null)?.from ?? '/';
      navigate(from, { replace: true });
    } catch (e) {
      setError(e instanceof ApiError ? e.userMessage : 'حصل خطأ غير متوقع');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <Flex align="center" justify="center" vertical gap={32} style={{ minHeight: '100%', boxSizing: 'border-box', background: colors.navy, padding: 24 }}>
      <img src="/logo-core-on-dark.svg" alt="Medix Core" style={{ height: 64 }} />

      <Card style={{ width: '100%', maxWidth: 400 }} styles={{ body: { padding: 32 } }}>
        <Typography.Title level={4} style={{ marginTop: 0, marginBottom: 4 }}>
          تسجيل الدخول
        </Typography.Title>
        <Typography.Paragraph type="secondary" style={{ marginBottom: 24 }}>
          ادخل ببيانات حسابك في الصيدلية
        </Typography.Paragraph>

        {error && <Alert type="error" title={error} showIcon style={{ marginBottom: 16 }} />}

        <Form<LoginRequest>
          layout="vertical"
          requiredMark={false}
          onFinish={onFinish}
          initialValues={{ tenantCode: localStorage.getItem(LAST_TENANT_KEY) ?? '' }}
          disabled={submitting}
        >
          {!isEdge && (
            <Form.Item label="كود الصيدلية" name="tenantCode" rules={[{ required: true, message: 'اكتب كود الصيدلية' }]}>
              <Input prefix={<ShopOutlined />} autoComplete="organization" dir="ltr" />
            </Form.Item>
          )}
          <Form.Item label="اسم المستخدم" name="userName" rules={[{ required: true, message: 'اكتب اسم المستخدم' }]}>
            <Input prefix={<UserOutlined />} autoComplete="username" dir="ltr" autoFocus />
          </Form.Item>
          <Form.Item label="كلمة المرور" name="password" rules={[{ required: true, message: 'اكتب كلمة المرور' }]}>
            <Input.Password prefix={<LockOutlined />} autoComplete="current-password" dir="ltr" />
          </Form.Item>
          <Button type="primary" htmlType="submit" block size="large" loading={submitting}>
            دخول
          </Button>
        </Form>
      </Card>

      <Typography.Text style={{ color: colors.mintDark, fontSize: 12 }}>Medix Core · إدارة الصيدليات</Typography.Text>
    </Flex>
  );
}
